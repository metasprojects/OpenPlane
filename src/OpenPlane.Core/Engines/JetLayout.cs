using System;
using System.Collections.Generic;

namespace OpenPlane.Core.Engines
{
    using Math = System.Math;

    /// <summary>One piece of an engine from front to back: where it lies (m from the front) and how far out its blades or walls go (m from the middle), at its front and its back.</summary>
    public sealed class JetSection
    {
        public string Id { get; internal set; } = "";
        public string Name { get; internal set; } = "";
        public double From { get; internal set; }
        public double To { get; internal set; }
        public double[] Hub { get; internal set; } = new double[2];
        public double[] Tip { get; internal set; } = new double[2];
        /// <summary>Rows of turning blades.</summary>
        public int Stages { get; internal set; }
        /// <summary>How hot and how squeezed the gas leaves it, at full power (K, times the air outside).</summary>
        public double OutK { get; internal set; }
        public double OutPressure { get; internal set; }
    }

    /// <summary>Where everything sits inside an engine: the room each piece needs for the gas that goes through it.</summary>
    public static class JetLayout
    {
        public static List<JetSection> Of(JetEngine e)
        {
            var d = e.Design; var g = e.GroundWet ?? e.Ground; bool fan = d.Bypass > 0, wet = d.AfterburnerK > 0, big = d.Bypass > 2;
            double r = e.FanM / 2, core = g.CoreKgS;
            // The ring the gas needs at a heat, pressure and speed (m²), and that ring around a middle line.
            double Room(double kg, double t, double p, double v) => kg / (p / (GasModel.R * t) * v);
            (double hub, double tip) Ring(double area, double middle) { double high = Math.Min(area / (2 * Math.PI * middle), 1.5 * middle); return (middle - high / 2, middle + high / 2); }
            double inTip = fan ? Math.Min(r * 0.92, Math.Sqrt(Room(core, g.T13, g.P13, 170) / (Math.PI * (1 - 0.55 * 0.55)))) : r, inHub = inTip * (fan ? 0.55 : 0.4), middle = Math.Max((inTip + inHub) / 2, 0.02);
            var back = Ring(Room(core, g.T3, g.P3, 130), middle * (fan ? 1 : 1.12));
            var burnIn = (hub: back.hub * 0.86, tip: Math.Min(back.tip * 1.16 + 0.01, r * 0.97));
            var hotIn = Ring(Room(core, g.T4, g.P3 * 0.95, 330), middle * 1.08); var hotOut = Ring(Room(core * 1.02, g.T5, g.P5, 260), middle * (big ? 1.35 : 1.08));
            hotOut = (Math.Max(hotOut.hub, middle * 0.35), Math.Min(hotOut.tip, r * (big ? 0.8 : 0.97)));
            double pipe = wet ? r * 0.98 : big ? hotOut.tip : Math.Min(r * 0.95, Math.Max(hotOut.tip, r * 0.8)), sea = 101325;
            double lip = Math.Sqrt(Math.Max(1e-4, Throat(e, e.Ground)) / Math.PI);
            var parts = new List<(JetSection s, double length)>();
            void Add(string id, string name, double length, double hub0, double hub1, double tip0, double tip1, int stages, double t, double p)
                => parts.Add((new JetSection { Id = id, Name = name, Hub = new[] { hub0, hub1 }, Tip = new[] { tip0, tip1 }, Stages = stages, OutK = t, OutPressure = p / sea }, length));
            if (fan) Add("fan", "Fan", e.FanStages * r * (big ? 0.62 : 0.42) + r * 0.12, r * 0.35, big ? r * 0.45 : inHub, r, big ? r : Math.Max(inTip, r * 0.94), e.FanStages, g.T13, g.P13);
            Add("compressor", "Compressor", e.CompressorStages * middle * (fan ? 0.24 : 0.2) + middle * 0.2, inHub, back.hub, inTip, back.tip, e.CompressorStages, g.T3, g.P3);
            Add("burner", "Burner", middle * 1.15, burnIn.hub, hotIn.hub, burnIn.tip, Math.Max(hotIn.tip, burnIn.tip * 0.94), 0, g.T4, g.P3 * 0.95);
            int rows = e.TurbineStages + e.FanTurbineStages;
            Add("turbine", "Turbine", rows * middle * 0.42 + middle * 0.15, hotIn.hub, hotOut.hub, hotIn.tip, hotOut.tip, rows, g.T5, g.P5);
            if (wet) Add("afterburner", "Afterburner", r * 2.6, 0, 0, pipe, pipe, 0, g.TOut, g.POut);
            else Add("pipe", "Exhaust cone", middle * 1.3, hotOut.hub, 0, hotOut.tip, big ? hotOut.tip * 0.86 : pipe * 0.94, 0, g.TOut, g.POut);
            Add("nozzle", "Nozzle", wet ? r * 1.35 : middle * 0.9, 0, 0, wet ? pipe : big ? hotOut.tip * 0.86 : pipe * 0.94, Math.Min(lip, pipe), 0, g.TOut, sea);
            // As long as such engines are; what the pieces need sets their shares.
            double sum = 0; foreach (var p in parts) sum += p.length;
            double k = e.LengthM / sum, at = 0;
            var made = new List<JetSection>();
            foreach (var (s, length) in parts) { s.From = at; at += length * k; s.To = at; made.Add(s); }
            return made;
        }

        /// <summary>The narrowest place of the (hot) nozzle (m²).</summary>
        public static double Throat(JetEngine e, JetPoint p)
        {
            double kg = (e.Mixed ? p.AirKgS : p.CoreKgS) + p.Fuel, t = p.TOut * 0.86, v = Math.Sqrt(1.33 * GasModel.R * t), pr = Math.Min(p.POut / 101325, 1.86);
            return kg / (p.POut / pr / (GasModel.R * t) * v);
        }
    }
}

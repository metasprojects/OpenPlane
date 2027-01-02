using System.Collections.Generic;

namespace OpenPlane.Core.Engines
{
    /// <summary>Ready-made propeller engines to start from: easy answers under plain names, none of them a real engine.</summary>
    public sealed class PropReady
    {
        public string Id { get; }
        public string Name { get; }
        public string Text { get; }
        private readonly PropAsk _ask;
        private PropReady(string id, string name, string text, PropAsk ask) { Id = id; Name = name; Text = text; _ask = ask; }
        public PropAsk Ask() => new PropAsk { Kind = _ask.Kind, Use = _ask.Use, PowerKw = _ask.PowerKw, High = _ask.High, Year = _ask.Year, Layout = _ask.Layout };

        private static PropAsk A(string kind, string use, double kw, double high, double year, string? layout = null) => new PropAsk { Kind = kind, Use = use, PowerKw = kw, High = high, Year = year, Layout = layout };

        public static readonly IReadOnlyList<PropReady> All = new[]
        {
            new PropReady("prop-v12", "Warbird V12", "Twelve cylinders in a V, for a slim fighter that is quick up high.", A(PropDesign.Piston, PropAsk.Fighter, 1150, 0.65, 1943, PropDesign.Vee)),
            new PropReady("prop-star18", "Big star engine", "Eighteen cylinders in two rings. Heavy, strong, takes a beating.", A(PropDesign.Piston, PropAsk.Fighter, 1500, 0.55, 1943, PropDesign.Radial)),
            new PropReady("prop-biplane", "Biplane star", "1930: a ring of cylinders and no blower.", A(PropDesign.Piston, PropAsk.Trainer, 330, 0.1, 1929, PropDesign.Radial)),
            new PropReady("prop-light", "Light plane", "Four flat cylinders, like most little planes today.", A(PropDesign.Piston, PropAsk.Light, 119, 0, 1975, PropDesign.Flat)),
            new PropReady("prop-racer", "Racer", "Everything for power near the ground.", A(PropDesign.Piston, PropAsk.Racer, 2300, 0.05, 1950, PropDesign.Vee)),
            new PropReady("prop-turbo-trainer", "Turboprop trainer", "Light, strong and simple to fly with.", A(PropDesign.Turboprop, PropAsk.Trainer, 900, 0.4, 2000)),
            new PropReady("prop-turbo-cargo", "Turboprop airlifter", "Four of these carry a tank.", A(PropDesign.Turboprop, PropAsk.Cargo, 3400, 0.4, 1995)),
            new PropReady("prop-electric", "Electric motor", "Quiet and cold, but the battery is heavy.", A(PropDesign.Electric, PropAsk.Light, 90, 0, 2022)),
        };
    }
}

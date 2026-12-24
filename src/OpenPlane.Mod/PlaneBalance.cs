using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using OpenPlane.Core.Design;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    internal static partial class PlaneBuilder
    {
        /// <summary>Where the plane balances with each of its usual loads (its presets and the default), and with the heaviest load behind that point.</summary>
        private static (List<(string name, float kg, Vector3 at)> usual, (string name, float kg, Vector3 at)? tail) WeaponLoads(AircraftDefinition def, GameObject prefab, double plainKg, Vector3 cg)
        {
            var usual = new List<(string, float, Vector3)>();
            var root = prefab.transform;
            var sets = prefab.GetComponentInChildren<WeaponManager>(true)?.hardpointSets;
            if (sets == null || !(plainKg > 0)) return (usual, null);
            // The game hangs each weapon's weight on the station's part, at that part's centre.
            (float kg, Vector3 moment) On(HardpointSet? s, WeaponMount? m)
            {
                float kg = 0; var sum = Vector3.zero; float one = MountMass(m);
                if (s?.hardpoints == null || IsOwnTurret(s) || !(one > 0)) return (0, sum);   // (turrets are part of the plane's own balance)
                foreach (var h in s.hardpoints)
                {
                    if (h?.part == null) continue;
                    var c = PartCentre(root, h.part);
                    if (Finite(c)) { kg += one; sum += c * one; }
                }
                return (kg, sum);
            }
            void Add(string name, Loadout? load)
            {
                if (load?.mounts == null) return;
                float kg = 0; var sum = Vector3.zero;
                for (int i = 0; i < load.mounts.Count && i < sets.Length; i++) { var (k, m) = On(sets[i], WeaponOf(load.mounts[i])); kg += k; sum += m; }
                if (kg > 1f) usual.Add((name, kg, (cg * (float)plainKg + sum) / ((float)plainKg + kg)));
            }
            var ps = def.aircraftParameters;
            foreach (var l in ps?.StandardLoadouts ?? new StandardLoadout[0]) if (l != null && !l.disabled) Add(l.Name, l.loadout);
            Add("default", ps?.DefaultPlayerLoadout);

            float room = WeaponCapacity.TryGetValue(def, out var most) && most > 0 ? most : float.MaxValue, heavy = 0; var back = Vector3.zero;
            foreach (var (kg, moment) in sets.Where(s => s?.weaponOptions != null)
                         .Select(s => s.weaponOptions.Where(o => o != null).Select(o => On(s, o)).OrderByDescending(x => x.kg).FirstOrDefault())
                         .Where(x => x.kg > 1f && x.moment.z / x.kg < cg.z).OrderBy(x => x.moment.z / x.kg))
                if (heavy + kg <= room) { heavy += kg; back += moment; }
            return (usual, heavy > 1f ? ("everything at the back", heavy, (cg * (float)plainKg + back) / ((float)plainKg + heavy)) : ((string, float, Vector3)?)null);
        }

        /// <summary>
        /// Keeps the plane steady in pitch with its weapons on (<see cref="GameEstimates.Steady"/>). It is balanced without them, and
        /// stations behind its balance point move that point back: 580 kg on a 6 t jump jet left it with next to no steadiness, and it tumbled
        /// in every flight. Returns the balance point halfway between empty and its usual load, which is where a hovering plane is held up.
        /// </summary>
        private static Vector3 BalanceWithWeapons(AircraftDefinition def, GameObject prefab, FlightReport flight, DesignStatsResult stats, Vector3 cg, StockAeroSet stock, List<string> notes)
        {
            double plain = flight.EmptyMassKg + 0.5 * flight.FuelMassKg;
            var (usual, tail) = WeaponLoads(def, prefab, plain, cg);
            if (usual.Count == 0 && tail == null) return cg;
            var middle = usual.Count > 0 ? (cg + usual.Aggregate(Vector3.zero, (a, l) => a + l.at) / usual.Count) / 2 : cg;

            var empty = MeasurePitch(prefab, cg, stock);
            double most = Math.Max(GameEstimates.MaxPitchReach, stock.Pitch.Stiffness > 0 ? Math.Min(stock.Pitch.Ratio, GameEstimates.MostStockPitchReach) : 0);
            GameEstimates.PitchLoad Load(Vector3 at, double reach) { var p = MeasurePitch(prefab, at, stock); return new GameEstimates.PitchLoad(p.Stiffness, p.Control, p.ControlStiffness, reach); }
            string Say(string name, float kg, Vector3 at) => $"{name} {kg:0} kg: balance point z {at.z:0.00}, reach {Reach(MeasurePitch(prefab, at, stock).Ratio)}";
            var worst = usual.OrderBy(l => l.at.z).Select(l => ((string name, float kg, Vector3 at)?)l).FirstOrDefault();
            string Now() => $"empty z {cg.z:0.00}, reach {Reach(empty.Ratio)}" + (worst is { } w ? "; " + Say(w.name, w.kg, w.at) : "") + (tail is { } t ? "; " + Say(t.name, t.kg, t.at) : "");
            string before = Now();
            // Balanced a little on the unstable side without weapons: the game's autopilot flies it, as it does the stock deltas.
            if (!(empty.Stiffness > 0) || !(empty.Control > 0)) { notes.Add("with weapons: " + before + " (left to the autopilot)"); return middle; }

            var loads = usual.Select(l => Load(l.at, most)).ToList();
            if (tail is { } heavy) loads.Add(Load(heavy.at, Math.Max(most, GameEstimates.MostStockPitchReach)));
            var moved = MovedParts(prefab);
            var root = prefab.transform;
            var parts = prefab.GetComponentsInChildren<AeroPart>(true).Where(p => p.wingArea > 0 && !moved.Contains(p) && FacesUp(root, p)).ToList();
            var (back, larger) = GameEstimates.Steady(new GameEstimates.PitchLoad(empty.Stiffness, empty.Control, empty.ControlStiffness, most), loads,
                                                      parts.Sum(p => (double)p.wingArea), 0.15 * Math.Max(1, stats.LengthM));
            if (back < 0.005 && larger < 1.01) { notes.Add("with weapons: " + before + ", steady"); return middle; }
            if (larger > 1.01) foreach (var p in PitchControls(prefab)) if (p.wingArea > 0) p.wingArea *= (float)larger;
            var shift = root.TransformDirection(Vector3.forward) * -(float)back;
            foreach (var p in parts) p.centerOfLift += Quaternion.Inverse(LiftFrame(p).rotation) * shift;
            empty = MeasurePitch(prefab, cg, stock);
            notes.Add($"with weapons: {before} -> fixed lift {back:0.00} m back, pitch controls x{larger:0.00}: {Now()}");
            Change($"Its weapons hang behind its balance point, so with them on it was close to tipping over backwards: OpenPlane moved its lift {back:0.00} m back" +
                   (larger > 1.01 ? $" and made its pitch controls {larger:0.0} times larger" : "") + ". Weapon stations nearer the balance point make this unnecessary.");
            return middle;
        }
    }
}

using System.Collections.Generic;
using OpenPlane.Core.Physics;
using UnityEngine;

namespace OpenPlane.Mod
{
    /// <summary>
    /// Shock drag from the plane's own shape (the area rule). The game's drag rises by the same small share near the speed of sound
    /// whatever the plane looks like; a shape lumpier than a good fighter's is held back by what it has over that.
    /// </summary>
    internal sealed class ShockDrag : MonoBehaviour
    {
        /// <summary>What a well shaped fighter has; the game's own drag stands for that much.</summary>
        private const double Usual = 0.027, Most = 0.08;

        /// <summary>The extra drag at its peak, as drag area (m²).</summary>
        public float PeakM2;
        private Aircraft? _plane;

        internal static void Fit(GameObject prefab, FlightReport flight, List<string> notes)
        {
            double peak = flight.Performance?.ShockDragPeak ?? 0;
            if (!(peak > 0) || !(flight.WingAreaM2 > 0)) return;
            double extra = System.Math.Min(Most, peak - Usual);
            notes.Add($"shock drag {peak:0.0000} at its peak" + (extra > 0.001 ? $", {extra:0.0000} over a good fighter's" : ", no more than a good fighter's"));
            if (extra > 0.001) prefab.AddComponent<ShockDrag>().PeakM2 = (float)(extra * flight.WingAreaM2);
        }

        private void Start() => _plane = LivePlane.Of(this);

        private void FixedUpdate()
        {
            var a = _plane;
            if (a == null || !a.LocalSim || a.rb == null || a.rb.isKinematic) return;
            var v = a.rb.linearVelocity;
            float speed = v.magnitude, sound = LevelInfo.GetSpeedOfSound(a.GlobalPosition().y);
            if (!(sound > 100f) || speed < Performance.ShockFrom * sound) return;
            float force = 0.5f * a.GetAirDensity() * speed * speed * PeakM2 * (float)Performance.ShockShare(speed / sound);
            var push = -v / speed * force;
            // Shared out over the parts by weight, so it slows the plane without turning it or straining its joints.
            if (a.simplePhysics || a.partLookup == null) { a.rb.AddForce(push); return; }
            float mass = 0;
            foreach (var p in a.partLookup) if (p != null && p.rb != null && !p.IsDetached()) mass += p.rb.mass;
            if (!(mass > 1f)) return;
            foreach (var p in a.partLookup) if (p != null && p.rb != null && !p.IsDetached()) p.rb.AddForce(push * (p.rb.mass / mass));
        }
    }
}

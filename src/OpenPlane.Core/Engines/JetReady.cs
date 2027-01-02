using System.Collections.Generic;

namespace OpenPlane.Core.Engines
{
    /// <summary>Ready-made engines to start from: easy answers under plain names, none of them a real engine.</summary>
    public sealed class JetReady
    {
        public string Id { get; }
        public string Name { get; }
        public string Text { get; }
        private readonly JetAsk _ask;
        private JetReady(string id, string name, string text, JetAsk ask) { Id = id; Name = name; Text = text; _ask = ask; }
        public JetAsk Ask() => new JetAsk { Use = _ask.Use, FanM = _ask.FanM, Far = _ask.Far, Afterburner = _ask.Afterburner, Nozzle = _ask.Nozzle, Year = _ask.Year };

        private static JetAsk A(string use, double fan, double far, bool burner, double year, string nozzle = JetDesign.Round) => new JetAsk { Use = use, FanM = fan, Far = far, Afterburner = burner, Year = year, Nozzle = nozzle };

        public static readonly IReadOnlyList<JetReady> All = new[]
        {
            new JetReady("light-fighter", "Light fighter", "For a small, quick fighter. One or two of them.", A(JetAsk.Fighter, 0.74, 0.3, true, 1995)),
            new JetReady("heavy-fighter", "Heavy fighter", "Big push, and a nozzle that moves for tight turns.", A(JetAsk.Fighter, 1.0, 0.3, true, 2005, JetDesign.Moving)),
            new JetReady("stealth-fighter", "Stealth fighter", "A flat nozzle that is hard to see from behind.", A(JetAsk.Fighter, 1.08, 0.25, true, 2015, JetDesign.Flat)),
            new JetReady("cold-war", "Cold War interceptor", "No fan, all speed, very thirsty.", A(JetAsk.Fighter, 0.8, 0, true, 1965)),
            new JetReady("first-jets", "First jets", "Early 1950s: heavy, simple, slow to spin up.", A(JetAsk.Fighter, 0.72, 0, false, 1951)),
            new JetReady("trainer", "Trainer", "Gentle and cheap to run, no afterburner.", A(JetAsk.Trainer, 0.55, 0.5, false, 1995)),
            new JetReady("bomber", "Bomber", "Plenty of push for hours without an afterburner.", A(JetAsk.Bomber, 1.15, 0.6, false, 1990)),
            new JetReady("business-jet", "Business jet", "Small, quiet, sips fuel.", A(JetAsk.Cargo, 0.8, 0.2, false, 2010)),
            new JetReady("airliner", "Airliner", "A huge fan that goes far on little fuel.", A(JetAsk.Cargo, 2.0, 0.7, false, 2010)),
            new JetReady("drone", "Drone", "Tiny and light, for something without a pilot.", A(JetAsk.Drone, 0.32, 0.6, false, 2015)),
        };
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace PB22Trident
{
    // Lamp and gauge test during the cockpit start-up. It starts with the boot picture (so after the first throttle input,
    // not while the screen waits for it). Every lamp has its own fixed delay on and off, like relays closing one by one.
    // The game keeps driving its lamps underneath: whatever it sets during the test is what each lamp goes back to.
    public partial class PB22Gauges
    {
        private const float LampsOn = 4.40f, LampsOff = 6.60f, TestEnd = 7.30f;      // seconds after the boot picture starts
        private const float SweepStart = 4.50f, SweepUp = 1.00f, SweepHold = 0.15f, SweepDown = 1.00f;

        private class TestLamp
        {
            public float on, off;
            public Behaviour img; public bool game, wrote;                 // the lamp image, the game's own state, what was last written
            public object plate; public Color plateColor; public bool lit;  // status cells have no lit image: their plate is coloured
        }

        // name, delay on (s), delay off (s)
        private static readonly Dictionary<string, float[]> Relays = new Dictionary<string, float[]>
        {
            { "lamp_MSL",       new[] { 0.02f, 0.21f } }, { "lamp_GEAR DN",    new[] { 0.14f, 0.05f } },
            { "lamp_BRAKE",     new[] { 0.07f, 0.28f } }, { "lamp_SLOW",       new[] { 0.19f, 0.11f } },
            { "lamp_ON SPD",    new[] { 0.04f, 0.17f } }, { "lamp_FAST",       new[] { 0.23f, 0.02f } },
            { "lamp_RADAR",     new[] { 0.11f, 0.25f } }, { "lamp_FCS",        new[] { 0.00f, 0.14f } },
            { "lamp_ENG L",     new[] { 0.16f, 0.08f } }, { "lamp_ENG R",      new[] { 0.21f, 0.12f } },
            { "lamp_FUEL",      new[] { 0.05f, 0.30f } }, { "lamp_MODE",       new[] { 0.25f, 0.19f } },
            { "lamp_HYD",       new[] { 0.09f, 0.00f } }, { "lamp_ELEC",       new[] { 0.01f, 0.23f } },
            { "lamp_FUEL FIRE", new[] { 0.18f, 0.07f } }, { "lamp_IFF",        new[] { 0.12f, 0.27f } },
            { "panel_GEAR",     new[] { 0.06f, 0.16f } }, { "panel_FLAP",      new[] { 0.22f, 0.04f } },
            { "panel_MSL WARN", new[] { 0.03f, 0.22f } }, { "panel_NOSE",      new[] { 0.10f, 0.09f } },
            { "panel_LEFT",     new[] { 0.17f, 0.18f } }, { "panel_RIGHT",     new[] { 0.13f, 0.26f } },
            { "panel_FIRE L",   new[] { 0.08f, 0.13f } }, { "panel_FIRE R",    new[] { 0.24f, 0.20f } },
        };

        // needle, delay (s), low stop, high stop; the round-the-dial ones (altimeters, compass) make one full turn instead
        private static readonly Dictionary<string, float[]> Sweeps = new Dictionary<string, float[]>
        {
            { "asi_L", new[] { 0.00f, -150f, 150f } }, { "asi_R", new[] { 0.09f, -150f, 150f } },
            { "rpm_L", new[] { 0.05f, -135f, 135f } }, { "rpm_R", new[] { 0.13f, -135f, 135f } },
            { "thr_L", new[] { 0.11f, -135f, 135f } }, { "thr_R", new[] { 0.03f, -135f, 135f } },
            { "fuel",  new[] { 0.18f, -120f, 120f } }, { "ff",    new[] { 0.07f, -135f, 135f } },
            { "noz",   new[] { 0.15f, -135f, 135f } }, { "brk",   new[] { 0.02f, -135f, 135f } },
            { "hyd",   new[] { 0.20f, -135f, 135f } }, { "oil",   new[] { 0.10f, -135f, 135f } },
            { "volt",  new[] { 0.04f, -135f, 135f } },
            { "alt_L", new[] { 0.06f } }, { "altk_L", new[] { 0.16f } }, { "alt_R", new[] { 0.12f } }, { "altk_R", new[] { 0.19f } },
            { "hdg",   new[] { 0.08f } },
        };
        private static readonly Color PlateLit = new Color(1f, 0.62f, 0.08f, 1f);

        private readonly List<TestLamp> testLamps = new List<TestLamp>();
        private FieldInfo bootingField;
        private Transform bootPicture;
        private float testTime = -1f;      // -1 = no test running
        private bool testDone, testFailed;

        private bool Booting()
        {
            if (bootingField == null)
            {
                var t = R.T("BootHandler");
                if (t != null) bootingField = t.GetField("IsBooting", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (bootingField == null) return false;
            }
            return (bool)bootingField.GetValue(null);
        }

        private void LateUpdate()
        {
            if (testFailed) return;
            try { RunTest(); }
            catch (Exception e)
            {
                testFailed = true; EndTest();
                Plugin.Log.LogWarning("PB-22 lamp test stopped: " + e);
            }
        }

        private void RunTest()
        {
            bool booting = aircraft != null && Booting();
            if (!booting) { if (testTime >= 0f) EndTest(); testDone = false; return; }
            if (testDone) return;
            if (testTime < 0f)
            {
                if (bootPicture == null)
                {
                    var strip = GameObject.Find("Annunciators");
                    if (strip == null || strip.transform.parent == null) return;
                    bootPicture = strip.transform.parent.Find("BootScreen/BootVideo");
                    if (bootPicture == null) return;
                }
                if (!bootPicture.gameObject.activeInHierarchy) return;      // still waiting for the throttle
                testTime = 0f; CollectLamps();
                Plugin.Log.LogInfo("PB-22 start-up test: " + testLamps.Count + " lamps, " + needles.Count + " needles");
            }
            if (Time.timeScale > 0f) testTime += Time.unscaledDeltaTime;
            foreach (var l in testLamps) DriveTestLamp(l);
            if (testTime >= TestEnd) { EndTest(); testDone = true; }
        }

        private void CollectLamps()
        {
            testLamps.Clear();
            foreach (var root in new[] { "Annunciators", "PanelLamps" })
            {
                var go = GameObject.Find(root); if (go == null) continue;
                foreach (Transform cell in go.transform)
                {
                    float[] d;
                    if (!Relays.TryGetValue(cell.name, out d)) continue;
                    var l = new TestLamp { on = LampsOn + d[0], off = LampsOff + d[1] };
                    var lit = cell.Find("lit");
                    if (lit != null) { l.img = lit.GetComponent(imageType) as Behaviour; if (l.img == null) continue; l.game = l.wrote = l.img.enabled; }
                    else
                    {
                        var off = cell.Find("off");
                        l.plate = off != null ? off.GetComponent(imageType) : null;
                        if (l.plate == null) continue;
                        l.plateColor = (Color)R.Get(l.plate, "color");
                    }
                    testLamps.Add(l);
                }
            }
        }

        private void DriveTestLamp(TestLamp l)
        {
            bool on = testTime >= l.on && testTime < l.off;
            if (l.img != null)
            {
                if (l.img.enabled != l.wrote) l.game = l.img.enabled;       // the game changed it since the last frame
                bool want = on || testTime < LampsOn && l.game;             // before the test the lamp is the game's, after its relay drops it is dark
                if (l.img.enabled != want) l.img.enabled = want;
                l.wrote = want;
            }
            else if (l.plate != null && l.lit != on) { l.lit = on; SetColor(l.plate, on ? PlateLit : l.plateColor); }
        }

        private static void SetColor(object graphic, Color c)
        {
            if (graphic == null || graphic.Equals(null)) return;
            var p = graphic.GetType().GetProperty("color"); if (p != null) p.SetValue(graphic, c, null);
        }

        private void EndTest()
        {
            foreach (var l in testLamps)
            {
                if (l.img != null) l.img.enabled = l.game;
                else if (l.lit) SetColor(l.plate, l.plateColor);
            }
            testLamps.Clear(); testTime = -1f;
        }

        // the needle's live angle, or its place in the sweep: up to the high stop, a short hold, back down, then onto the live value
        private float Swept(string id, float live)
        {
            float[] s;
            if (testTime < 0f || !Sweeps.TryGetValue(id, out s)) return live;
            float t = testTime - SweepStart - s[0], total = SweepUp + SweepHold + SweepDown;
            if (t <= 0f || t >= total) return live;
            float k = t < SweepUp ? t / SweepUp : t < SweepUp + SweepHold ? 1f : 1f - (t - SweepUp - SweepHold) / SweepDown;
            k = Mathf.SmoothStep(0f, 1f, k);
            if (s.Length == 1) return live + 360f * k;
            float w = Mathf.Clamp01(Mathf.Min(t, total - t) / 0.2f);
            return Mathf.Lerp(live, Mathf.Lerp(s[1], s[2], k), w);
        }
        private bool Sweeping(string id)
        {
            float[] s;
            return testTime >= 0f && Sweeps.TryGetValue(id, out s) && testTime > SweepStart + s[0] && testTime < SweepStart + s[0] + SweepUp + SweepHold + SweepDown;
        }
    }
}

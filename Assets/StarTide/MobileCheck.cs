#if UNITY_STANDALONE
using System.Collections;
using System.IO;
using UnityEngine;

namespace Tide
{
    public sealed partial class TideGame
    {
        private static Rect? _qaSafeArea;

        // Drive the same hit testing, gestures, navigation and render passes as
        // the phone without writing preferences or touching the host clipboard.
        internal static IEnumerator MobileProbe(string prefix)
        {
            var g = _instance;
            if (!MobileUI || !g._qa)
            {
                PlayCheck.Fail("Mobile probe requires -tideQA -mobileUI");
                yield break;
            }
            g._labKey = Pref + "MobileProbe.";
            if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-qaCutout") >= 0)
                _qaSafeArea = new Rect(80, 28, Screen.width - 96, Screen.height - 42);
            int assertions = 0;
            void Check(bool ok, string name)
            {
                if (!ok) PlayCheck.Fail("Mobile: " + name);
                assertions++;
            }
            IEnumerator Capture(string name)
            {
                yield return new WaitForEndOfFrame();
                var pixels = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                try
                {
                    pixels.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                    CheckFrame(pixels);
                    File.WriteAllBytes(Path.Combine("Captures", prefix + "-" + name + ".png"), pixels.EncodeToPNG());
                }
                finally { Destroy(pixels); }
                Debug.Log($"QA mobile {name} {g._page} {Screen.width}x{Screen.height}");
            }
            IEnumerator Tap(Rect rect)
            {
                var point = g.ScaledDialog ? DialogCenter + (rect.center - DialogCenter) * DialogScale : rect.center;
                g.SetTestPointer(point, true, true, false);
                yield return null;
                g.SetTestPointer(point, false, false, true);
                yield return null;
            }
            IEnumerator Back()
            {
                g.SetTestPointer(NoPointer, false, false, false, true);
                yield return null;
            }
            IEnumerator StartMatch()
            {
                float deadline = Time.realtimeSinceStartup + 5;
                while (g._page == Page.Launch && Time.realtimeSinceStartup < deadline) yield return null;
                Check(g._page == Page.Match && g._battle != null, "launch");
                yield return new WaitForSecondsRealtime(.38f);
            }
            yield return new WaitForSecondsRealtime(.7f);
            Check(g._font != null && g._font.name == "StarTideSC" && g._font.HasCharacter('噬'), "Chinese font");
            Check(g._page == Page.Title && g._battle == null, "cold start");
            // A laboratory spike must not permanently pin the upload size for
            // a later light scene. Also check the last record of a partial row.
            using (var upload = new ParticleData(1, "_TestData", "_TestTex"))
            {
                var properties = new MaterialPropertyBlock();
                var records = new Vector4[16384];
                records[300] = new Vector4(1, 2, 3, 4);
                upload.Bind(properties, records, records.Length);
                for (int i = 0; i < 100; i++) upload.Bind(properties, records, 301);
                var texture = properties.GetTexture("_TestTex") as Texture2D;
                Check(texture && texture.height <= 8 && texture.GetPixel(44, 1).b == 3f, "reduce particle upload after spike");
            }
            yield return Capture("title");
            yield return Tap(MuteButton);
            Check(g._muted, "mute");
            yield return Tap(MuteButton);
            yield return Tap(g.Row(4));
            Check(g._page == Page.Settings && !g._muted, "settings");
            Check(g._particles == 1 && g._music == 8 && g._effects == 8 && g._startSpeed == 1, "fresh install defaults");
            Vector2 Volume(float x) => DialogCenter + (new Vector2(g.Row(1).x + 185 + x, g.Row(1).center.y) - DialogCenter) * DialogScale;
            g.SetTestPointer(Volume(2), true, true, false);
            yield return null;
            Check(g._music == 1, "first volume step");
            g.SetTestPointer(Volume(-5), false, true, false);
            yield return null;
            Check(g._music == 0, "volume minimum");
            g.SetTestPointer(Volume(105), false, true, false);
            yield return null;
            Check(g._music == 10, "volume maximum");
            g.SetTestPointer(Volume(80), false, false, true);
            yield return null;
            yield return Capture("settings");
            yield return Tap(BackButton);
            yield return Tap(g.Row(3));
            Check(g._page == Page.Guide, "guide");
            yield return Capture("guide");
            yield return Back();
            yield return Tap(g.Row(0));
            Check(g._page == Page.Teams, "team selection");
            yield return Capture("teams");
            yield return Tap(g.Row(2));
            yield return StartMatch();
            Check(g._battle?.commander == 2 && !g.LabPlaying, "commander");
            MatchViewport(out float fit, out var origin);
            ComputeViewport(out float scale, out float ox, out float oy);
            Rect Button(int i) => MobileButton(origin.x, i);
            Rect Target(Vector2 position) => new Rect(origin + ArenaView.ToCanvas(position) * fit, Vector2.zero);
            Rect safe = PlayArea();
            if (_qaSafeArea.HasValue)
                Check(safe.x == 80 && safe.y == 14 && safe.xMax == Screen.width-16 &&
                      safe.yMax == Screen.height-28, "notch and system inset coordinates");
            Check(ox + Button(0).xMin * scale >= safe.xMin - .1f &&
                  ox + (origin.x + MatchWidth * fit) * scale <= safe.xMax + .1f &&
                  oy + origin.y * scale >= safe.yMin - .1f &&
                  oy + (origin.y + RefH * fit) * scale <= safe.yMax + .1f, "safe viewport bounds");
            var red = Target(g._battle.bases[0].p);
            var middle = Target(new Vector2(.5f, .5f));
            var screen = new Vector2(ox + red.x * scale, Screen.height - oy - red.y * scale);
            Check((CanvasPoint(screen) - red.center).sqrMagnitude < .001f, "pointer registration");
            yield return Tap(red);
            Check(g._focusTarget == 0, "lock");
            yield return new WaitForSecondsRealtime(1.75f);
            yield return Capture("command");
            yield return Tap(red);
            Check(g._focusTarget == -1 && !g._battle.aimPoint.HasValue, "unlock");
            // Simulate a slow drawing frame without blocking the main thread.
            g.SetTestPointer(red.center, true, true, false);
            yield return null;
            g._aimStartTime -= .6f;
            g.SetTestPointer(red.center, false, false, true);
            yield return null;
            Check(g._focusTarget == 0, "single-frame tap during a stall");
            yield return Tap(red);
            g.SetTestPointer(red.center, true, true, false);
            yield return null;
            g._aimStartTime -= .6f;
            g.SetTestPointer(red.center, false, true, false);
            yield return null;
            g.SetTestPointer(red.center, false, false, true);
            yield return null;
            Check(g._focusTarget == -1 && !g._battle.aimPoint.HasValue, "hold releases to auto fire");
            g.SetTestPointer(red.center, true, true, false);
            yield return null;
            g.SetTestPointer(middle.center, false, true, false);
            yield return null;
            Check(g._battle.aimPoint.HasValue && (g._battle.aimPoint.Value - Vector2.one * .5f).sqrMagnitude < .001f, "drag aim");
            g.SetTestPointer(middle.center, false, false, true);
            yield return null;
            Check(!g._battle.aimPoint.HasValue, "auto fire");
            int speed = g._speedIndex;
            for (int i = 1; i <= 4; i++)
            {
                yield return Tap(Button(1));
                Check(g._speedIndex == (speed + i) % 4, "cycle speed");
            }
            yield return Tap(Button(2));
            Check(g._muted, "rail mute");
            yield return Tap(Button(5));
            Check(!g._hudVisible, "hide rail");
            MatchViewport(out var fullFit, out var fullOrigin);
            Check(fullFit >= fit && Mathf.Abs(fullOrigin.x + MatchWidth * fullFit * .5f - RefW * .5f) < .01f,
                "recenter hidden HUD");
            yield return Capture("hidden");
            yield return Tap(new Rect(origin.x + 120 * fit, 240, 1, 1));
            Check(g._hudVisible, "restore rail");
            yield return Tap(Button(0));
            int stopped = g._battle.tick;
            yield return Capture("pause");
            yield return Back();
            Check(g._page == Page.Match && g._battle.tick == stopped, "back resumes pause");
            g.OnApplicationPause(true);
            g.OnApplicationPause(false);
            yield return null;
            Check(g._paused && g._page == Page.Pause && g._battle.tick == stopped, "suspend");
            yield return Tap(g.Row(0));
            int seed = g._seed;
            yield return Tap(Button(3));
            Check(g._page == Page.Replay && g._paused, "confirm replay");
            yield return Tap(g.Row(0));
            Check(g._page == Page.Match && g._seed == seed && g._battle.tick < stopped, "same seed");
            yield return Tap(Button(4));
            Check(g._page == Page.NewSeed && g._paused, "confirm new seed");
            yield return Tap(g.Row(1));
            Check(g._seed == seed && !g._paused, "cancel new seed");
            yield return Back();
            yield return Tap(g.Row(3));
            Check(g._page == Page.Leave, "leave confirmation");
            yield return Tap(g.Row(0));
            Check(g._page == Page.Title && g._battle == null, "home");
            yield return Tap(g.Row(2));
            Check(g._page == Page.Lab, "laboratory");
            yield return Capture("presets");
            yield return Tap(Category(1));
            yield return Tap(g.LabPageTab(1));
            Check(g.MobileFirstRow == 5, "options pagination");
            yield return Tap(g.LabPageTab(0));
            yield return Tap(Scope(1));
            yield return Capture("values");
            yield return Tap(MobileValue(g.MobileLine(1)));
            Check(g._labEdit?.Key == "start", "keypad");
            foreach (int key in new[] { 12, 9, 8 }) yield return Tap(LabKey(key));
            yield return Capture("keypad");
            yield return Tap(KeypadApply);
            Check(g._labEdit == null && g._labDraft.teams[0].start == 1e6 &&
                  g._labDraft.teams[1].start != 1e6, "scientific notation per team");
            yield return Tap(MobileValue(g.MobileLine(1)));
            yield return Tap(LabKey(1));
            yield return Back();
            Check(g._page == Page.Lab && g._labEdit == null && g._labDraft.teams[0].start == 1e6, "cancel edit");
            yield return Tap(Category(9));
            yield return Capture("skills");
            yield return Tap(LabLibrary);
            Check(g._labGroup == Archive, "saved presets");
            yield return Capture("archive");
            yield return Tap(LabLaunch);
            yield return StartMatch();
            Check(g.LabPlaying && g._battle.commander < 0, "lab spectate");
            yield return Back();
            yield return Tap(g.Row(4));
            Check(g.ShowingResults, "settle");
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Capture("rank");
            for (int i = 1; i <= 2; i++)
            {
                yield return Tap(ReportButton(i));
                Check(g.CurrentReport == i, "report tab");
                yield return Capture(i == 1 ? "radar" : "firepower");
            }
            yield return Tap(ReportButton(3));
            Check(g.LabPlaying && !g.ShowingResults, "replay");
            yield return Back();
            yield return Tap(g.Row(4));
            yield return Tap(ReportButton(4));
            Check(g._page == Page.Title && g._battle == null, "exit report");
            yield return Tap(g.Row(1));
            yield return StartMatch();
            Check(g._battle.commander < 0 && g._battle.lab == null, "standard spectate");
            Debug.Log($"QA mobile complete: {assertions} assertions");
            PlayCheck.controlsComplete = true;
        }
    }
}
#endif

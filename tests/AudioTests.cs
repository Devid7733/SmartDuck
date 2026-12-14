using System;
using System.IO;
using System.Web.Script.Serialization;

namespace SmartDuck
{
    internal static class AudioTests
    {
        // Only the Windows mixer is simulated. All detection, timing and writes use the app code.
        private sealed class Mixer : Wasapi.ISimpleAudioVolume
        {
            public float Level = .8f;
            public bool Offline;
            public int GetMasterVolume(out float value) { value = Level; return Offline ? -1 : 0; }
            public int SetMasterVolume(float value, ref Guid context)
            {
                if (Offline) return -1;
                Level = value;
                return 0;
            }
            public int GetMute(out bool muted) { muted = false; return 0; }
            public int SetMute(bool muted, ref Guid context) { throw new NotSupportedException(); }
        }

        private sealed class Playback
        {
            public readonly DuckConfig Settings = DuckConfig.Default();
            public readonly Mixer Music = new Mixer();
            public readonly Mixer Second = new Mixer { Level = .6f };
            public readonly DuckingEngine Engine;
            public long Time;
            public Playback() { Engine = new DuckingEngine(Settings); }
            public void Play(int ticks, float peak = .2f, string source = "call", string device = "speakers")
            {
                for (int i = 0; i < ticks; i++)
                {
                    var frame = new AudioFrame(device);
                    if (device == "speakers")
                    {
                        frame.Targets.Add("music", Music);
                        frame.Targets.Add("other", Second);
                    }
                    frame.AddPeak(source, "Call", peak);
                    Engine.Update(frame, Time += 25);
                }
            }
        }

        private static void Expect(float actual, float expected)
        {
            if (Math.Abs(actual - expected) > .0001f || float.IsNaN(actual))
                throw new Exception("expected " + expected + ", got " + actual);
        }

        private static int failures;
        private static void Test(string name, Action<Playback> test)
        {
            try { test(new Playback()); Console.WriteLine("PASS " + name); }
            catch (Exception e) { failures++; Console.WriteLine("FAIL " + name + " - " + e.Message); }
        }

        public static int Main()
        {
            Test("Two loud samples do not start the hold", p => {
                p.Play(2); p.Play(10, 0); Expect(p.Music.Level, .8f);
            });
            Test("Independent sounds cannot combine to trigger", p => {
                for (int i = 0; i < 12; i++) p.Play(1, .2f, (i % 2).ToString());
                Expect(p.Music.Level, .8f);
            });
            Test("Below threshold stays quiet", p => {
                p.Play(30, .07f); Expect(p.Music.Level, .8f);
            });
            Test("A sustained signal exactly at the configured threshold triggers", p => {
                p.Play(20, .08f); Expect(p.Music.Level, .24f);
            });
            Test("Sustained sound reaches 30% within 275 ms", p => {
                p.Play(5);
                if (p.Music.Level <= .24f || p.Music.Level >= .8f) throw new Exception("missing smooth transition");
                p.Play(6); Expect(p.Music.Level, .24f);
            });
            Test("Installer defaults match the response time", p => {
                var cfg = new JavaScriptSerializer().Deserialize<DuckConfig>(File.ReadAllText("assets/default-config.json"));
                p.Settings.FadeDownMs = cfg.FadeDownMs;
                p.Play(11); Expect(p.Music.Level, .24f);
            });
            Test("Hold and fade then restore exactly", p => {
                p.Play(20); p.Play(59, 0); Expect(p.Music.Level, .24f);
                p.Play(61, 0); Expect(p.Music.Level, .8f);
            });
            Test("User adjustment affects only that session and sets the next baseline", p => {
                p.Play(20); p.Music.Level = .4f; p.Play(2);
                Expect(p.Music.Level, .4f); Expect(p.Second.Level, .18f);
                p.Play(125, 0); Expect(p.Music.Level, .4f); Expect(p.Second.Level, .6f);
                p.Play(20); Expect(p.Music.Level, .12f);
            });
            Test("Adjustment just before pause wins", p => {
                p.Play(20); p.Music.Level = .45f; p.Engine.Reset(); Expect(p.Music.Level, .45f);
            });
            Test("Exit while paused leaves new volume alone", p => {
                p.Play(20); p.Engine.Reset(); Expect(p.Music.Level, .8f);
                p.Music.Level = .5f; p.Engine.Reset(); Expect(p.Music.Level, .5f);
            });
            Test("Quick resume clears the hold and pending detection", p => {
                p.Play(20); p.Engine.Reset(); p.Time += 250; p.Play(15, 0); Expect(p.Music.Level, .8f);
                p.Play(2); p.Engine.Reset(); p.Play(1); Expect(p.Music.Level, .8f);
            });
            Test("Switch outputs restores the previous mixer immediately", p => {
                p.Play(20); p.Play(1, 0, "call", "headphones"); Expect(p.Music.Level, .8f);
                p.Play(1, 0); Expect(p.Music.Level, .8f);
            });
            Test("Disconnected output retries once the session returns", p => {
                p.Play(20); p.Music.Offline = true; p.Play(125, 0, "call", "headphones");
                p.Music.Offline = false; p.Play(1, 0); Expect(p.Music.Level, .8f);
            });
            Test("Disconnected output respects a newer mixer level", p => {
                p.Play(20); p.Music.Offline = true; p.Engine.Reset();
                p.Music.Offline = false; p.Music.Level = .55f; p.Play(1, 0); Expect(p.Music.Level, .55f);
            });
            Test("Zero delay starts recovery immediately", p => {
                p.Settings.CooldownSeconds = 0; p.Play(20); p.Play(2, 0);
                if (p.Music.Level <= .24f) throw new Exception("still held");
            });
            Test("Saved custom fade timing is respected", p => {
                p.Settings.FadeDownMs = 600; p.Play(12);
                if (p.Music.Level <= .4f) throw new Exception("custom fade was shortened");
                p.Play(20); Expect(p.Music.Level, .24f);
            });
            Test("Existing 350 ms fades make room for speech earlier", p => {
                p.Settings.FadeDownMs = 350; p.Play(8);
                // The previous engine still had the mixer at 43.8% at 200 ms.
                if (p.Music.Level >= .438f || p.Music.Level <= .24f)
                    throw new Exception("expected a faster partial drop, got " + p.Music.Level);
                p.Play(8); Expect(p.Music.Level, .24f);
            });
            Test("A second spike cannot steal the trigger label", p => {
                p.Play(2);
                var frame = new AudioFrame("speakers");
                frame.AddPeak("call", "Call", .2f);
                frame.AddPeak("notification", "Ping", .9f);
                p.Engine.Update(frame, p.Time += 25);
                if (!p.Engine.Triggered || frame.LoudestApp != "Ping")
                    throw new Exception("meter should still show the loudest signal");
                if (p.Engine.TriggerApp != "Call") throw new Exception("reported " + p.Engine.TriggerApp);
                Expect(p.Engine.TriggerPeak, .2f);
            });
            Test("A delayed poll cannot finish a stale attack", p => {
                p.Play(2); p.Time += 500; p.Play(1); Expect(p.Music.Level, .8f);
            });
            Test("Manual changes during fade-up survive recovery", p => {
                p.Play(20); p.Play(90, 0); p.Music.Level = .32f;
                p.Play(60, 0); Expect(p.Music.Level, .32f);
            });
            Test("A failed mixer read does not block the other target", p => {
                p.Music.Offline = true; p.Play(20); Expect(p.Second.Level, .18f);
                p.Music.Offline = false; p.Play(1); Expect(p.Music.Level, .24f);
            });
            return failures;
        }
    }
}

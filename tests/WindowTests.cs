using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    // Compile into the application sources with /main:KeyWindow.WindowTests /target:exe.
    internal static class WindowTests
    {
        private const int Down = 0x100, Up = 0x101;
        private static readonly Keys[] Repeating = { Keys.D1, Keys.D2, Keys.D3, Keys.E };
        private static long now;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint MapVirtualKey(uint code, uint mapType);

        private sealed class Stroke
        {
            internal long Time;
            internal int Message;
            internal Keys Key;
            internal uint Data;
        }

        // Never shown. Only the handles created here can be passed to ForTest.
        private sealed class Receiver : NativeWindow, IDisposable
        {
            internal readonly List<Stroke> Events = new List<Stroke>();
            internal bool Activated;
            internal int KeyboardMessages;

            internal Receiver()
            {
                CreateHandle(new CreateParams {
                    Caption = "Window message test",
                    Style = unchecked((int)0x80000000), // WS_POPUP without WS_VISIBLE
                    ExStyle = 0x08000080 // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                });
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == 0x0007 || (m.Msg == 0x0006 && (m.WParam.ToInt64() & 0xffff) != 0))
                    Activated = true;
                if (m.Msg >= 0x100 && m.Msg <= 0x109)
                {
                    KeyboardMessages++;
                    if (m.Msg == Down || m.Msg == Up || m.Msg == 0x104 || m.Msg == 0x105)
                        Events.Add(new Stroke {
                            Time = now, Message = m.Msg, Key = (Keys)m.WParam.ToInt32(),
                            Data = unchecked((uint)m.LParam.ToInt64())
                        });
                    m.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
        }

        private static void Check(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        private static void Advance(Engine engine, long end, bool paused)
        {
            while (now < end)
            {
                ++now;
                engine.Tick(now, paused);
                Application.DoEvents();
            }
        }

        private static Target Bind(Receiver receiver)
        {
            Target target = Target.ForTest(receiver.Handle);
            Check(target.Valid, "Receiver was invalid immediately after binding.");
            return target;
        }

        private static void TestProbe()
        {
            using (Receiver receiver = new Receiver())
            {
                Engine engine = new Engine(Bind(receiver), TestProfiles.WithRules());
                now = 0;
                engine.Probe(Keys.D1, now);
                Application.DoEvents();
                while (now < 200 && engine.Running)
                    Advance(engine, now + 1, false);
                Check(receiver.Events.Count == 2, "Expected exactly one probe pair by 200 ms.");
                uint scan = MapVirtualKey((uint)Keys.D1, 0);
                Check(scan > 0 && scan <= 255, "Missing scan code for D1.");
                uint bits = (scan << 16) | 1u;
                Stroke down = receiver.Events[0], up = receiver.Events[1];
                Check(down.Message == Down && down.Key == Keys.D1 && down.Data == bits,
                      "Invalid probe keydown or lParam: " + down.Data.ToString("X8"));
                Check(up.Message == Up && up.Key == Keys.D1 && up.Data == (bits | 0xc0000000u),
                      "Invalid probe keyup or lParam: " + up.Data.ToString("X8"));
                engine.Stop();
                Application.DoEvents();
                Check(receiver.Events.Count == 2 && !receiver.Activated, "Probe duplicated input or took focus.");
                Console.WriteLine("PASS probe, keydown/up lParams and destination");
            }
        }

        private static void CheckSequence(List<Stroke> events, long start, bool released, int minRepeats)
        {
            HashSet<Keys> held = new HashSet<Keys>();
            Dictionary<Keys, List<long>> times = new Dictionary<Keys, List<long>>();
            foreach (Keys key in Repeating) times.Add(key, new List<long>());
            times.Add(Keys.D4, new List<long>());
            foreach (Stroke s in events)
            {
                Check(times.ContainsKey(s.Key), "Unexpected key " + s.Key);
                if (s.Message == Down)
                {
                    Check(held.Add(s.Key), "Duplicate down for " + s.Key);
                    times[s.Key].Add(s.Time);
                }
                else
                    Check(s.Message == Up && held.Remove(s.Key), "Unexpected release or message for " + s.Key);
            }
            List<Stroke> four = events.FindAll(s => s.Key == Keys.D4);
            Check(four.Count == (released ? 2 : 1) && four[0].Message == Down && four[0].Time == start,
                  "D4 must stay down from the first tick without any repeated presses.");
            if (released)
                Check(four[1].Message == Up && four[1].Time == now, "D4 did not release on pause or stop.");
            Check(!released || held.Count == 0, "Keys remained down after pause or stop.");
            foreach (Keys key in Repeating)
            {
                List<long> t = times[key];
                Check(t.Count >= minRepeats, "Too few repeats for " + key);
                for (int i = 1; i < t.Count; i++)
                {
                    long interval = t[i] - t[i - 1];
                    Check(interval >= 450 && interval <= 550, key + " interval " + interval + " ms.");
                }
            }
        }

        private static void TestSchedule()
        {
            using (Receiver receiver = new Receiver())
            {
                Profile profile = TestProfiles.WithRules();
                foreach (Keys key in new[] { Keys.D1, Keys.D2, Keys.D3, Keys.D4, Keys.E })
                    Check(profile.Rules.Exists(delegate(KeyRule r) { return r.Key == key; }), "Missing rule " + key);
                Engine engine = new Engine(Bind(receiver), profile);
                now = 0;
                engine.Start(now);
                engine.Tick(now, false);
                Application.DoEvents();
                Advance(engine, 2800, false);
                CheckSequence(receiver.Events, 0, false, 5);
                Advance(engine, 2801, true);
                CheckSequence(receiver.Events, 0, true, 5);
                int count = receiver.Events.Count;
                Advance(engine, 4000, true);
                Check(engine.Running && receiver.Events.Count == count, "Paused engine stopped or sent more keys.");
                receiver.Events.Clear();
                Advance(engine, 5220, false);
                CheckSequence(receiver.Events, 4001, false, 2);
                engine.Stop();
                Application.DoEvents();
                Check(!engine.Running && !receiver.Activated, "Engine still running or receiver activated.");
                CheckSequence(receiver.Events, 4001, true, 2);
                Console.WriteLine("PASS 1/2/3/E 450-550 ms, 4 held continuously, pause, resume and stop");
            }
        }

        private static void TestHold()
        {
            using (Receiver receiver = new Receiver())
            {
                Profile profile = TestProfiles.WithRules();
                profile.Rules.RemoveAll(r => r.Key != Keys.D4);
                KeyRule four = profile.Rules[0];
                Check(four.Hold && four.Pause && four.Interval == 200 && four.RandomMs == 50 && four.PressMs == 0,
                      "D4 default must be a pausable hold without repeat timing.");
                Engine engine = new Engine(Bind(receiver), profile);
                now = 0;
                engine.Start(now);
                Application.DoEvents();
                Advance(engine, 800, false);
                List<Stroke> log = receiver.Events;
                Check(log.Count == 1 && log[0].Key == Keys.D4 && log[0].Message == Down, "Hold repeated or released early.");
                Advance(engine, 1000, true);
                Check(log.Count == 2 && log[1].Message == Up && log[1].Time == 801, "Hold did not release on pause.");
                Advance(engine, 1800, false);
                Check(log.Count == 3 && log[2].Message == Down && log[2].Time == 1001, "Hold failed to resume.");
                engine.Stop();
                Application.DoEvents();
                Check(log.Count == 4 && log[3].Message == Up && log[3].Time == now && !receiver.Activated,
                      "Hold failed to release on stop or activated receiver.");
                engine.Stop();
                Advance(engine, 2000, false);
                Check(log.Count == 4 && engine.FourCount == 2 && engine.FourBackgroundCount == 2,
                      "Idle tick or second stop sent extra D4 events, or hold counters were incorrect.");
                engine.Probe(Keys.D4, now);
                Application.DoEvents();
                Advance(engine, 2200, false);
                Check(!engine.Running && log.Count == 6 && log[4].Message == Down && log[4].Key == Keys.D4
                      && log[5].Message == Up && log[5].Key == Keys.D4 && log[5].Time == 2080,
                      "One-shot D4 must release even when the profile uses hold.");
                Console.WriteLine("PASS default hold, pause, resume, repeated stop and one-shot D4");
            }
        }

        private static void TestExplicitRepeat()
        {
            using (Receiver receiver = new Receiver())
            {
                Profile profile = TestProfiles.WithRules();
                profile.Rules.Clear();
                profile.Rules.Add(new KeyRule { Key=Keys.D4, Interval=100, PressMs=50, Pause=true });
                Engine engine = new Engine(Bind(receiver), profile);
                now = 0;
                engine.Start(now);
                Application.DoEvents();
                Advance(engine, 250, false);
                Check(receiver.Events.Count == 6, "Expected three explicit D4 pairs before the gap.");
                for (int i = 0; i < 6; i++)
                {
                    Stroke s = receiver.Events[i];
                    Check(s.Key == Keys.D4 && s.Message == (i % 2 == 0 ? Down : Up) && s.Time == i * 50,
                          "Expected explicit D4 repeat every 100 ms, held for 50 ms.");
                }
                receiver.Events.Clear();
                now = 1000; // Simulate a late timer callback after missed D4 cycles.
                engine.Tick(now, false);
                Application.DoEvents();
                Advance(engine, 1099, false);
                List<Stroke> log = receiver.Events;
                Check(log.Count == 2 && log[0].Message == Down && log[0].Time == 1000
                      && log[1].Message == Up && log[1].Time == 1050, "Missed ticks caused a burst or altered D4 timing.");
                Advance(engine, 1100, false);
                Check(log.Count == 3 && log[2].Message == Down, "D4 cadence did not recover after a gap.");
                engine.Stop();
                Application.DoEvents();
                Check(log.Count == 4 && log[3].Message == Up && !receiver.Activated, "Missing final release or focus changed.");
                Console.WriteLine("PASS explicit D4 repeat, missed ticks skipped without a burst");
            }
        }

        private static void TestAimWait()
        {
            using (Receiver receiver = new Receiver())
            {
                Engine engine = new Engine(Bind(receiver), TestProfiles.WithRules());
                engine.Start(now=0);
                Application.DoEvents();
                engine.Tick(now=15,false,true);
                Application.DoEvents();
                Check(!engine.FourHeld && receiver.Events.Count==10, "All five keys must be released on aim wait.");
                engine.Tick(now=2000,false,true);
                Application.DoEvents();
                Check(receiver.Events.Count==10, "Unexpected presses during aim wait.");
                engine.Tick(now=2020,false);
                Application.DoEvents();
                Check(engine.FourHeld && engine.FourCount==2 && receiver.Events.Count==15,"Resume all keys once after aim wait.");
                engine.Tick(now=2035,false,true);
                engine.Stop();
                engine.Tick(now=3500,false);
                Application.DoEvents();
                Check(!engine.FourHeld && !engine.Running && receiver.Events.Count==20, "Stop during aim wait must not restart.");
                Console.WriteLine("PASS aim wait releases, defers new presses, resumes once, stop while waiting");
            }
        }

        private static void TestClosedTarget()
        {
            using (Receiver receiver = new Receiver())
            {
                Target target = Bind(receiver);
                Engine engine = new Engine(target, TestProfiles.WithRules());
                now = 0;
                engine.Start(now);
                Advance(engine, 100, false);
                Check(receiver.Events.Count > 0 && !receiver.Activated, "Closure test did not start correctly.");
                receiver.Dispose();
                Check(!target.Valid, "Destroyed receiver remained valid.");
                bool rejected = false;
                try { engine.Tick(++now, false); }
                catch (InvalidOperationException) { rejected = true; }
                catch (Win32Exception) { rejected = true; }
                Check(rejected || !engine.Running, "Engine continued after receiver destruction.");
                Application.DoEvents();
                Check(!target.Valid, "Closed target was rebound.");
                Console.WriteLine("PASS target invalidation and rejection after destruction");
            }
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                using (Receiver control = new Receiver())
                {
                    TestProbe();
                    TestSchedule();
                    TestHold();
                    TestExplicitRepeat();
                    TestAimWait();
                    TestClosedTarget();
                    Application.DoEvents();
                    Check(control.KeyboardMessages == 0 && !control.Activated, "Control received input or focus.");
                    Console.WriteLine("PASS hidden control untouched, no test window activated");
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAIL " + ex);
                return 1;
            }
        }
    }
}

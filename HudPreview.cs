using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KeyWindow
{
    // Diagnostic only. The owner thread selects the target and paints. The MTA
    // owns the capture session and publishes at most one unconsumed frame.
    internal sealed class HudPreview : IDisposable
    {
        readonly Surface owner;
        readonly Func<Target> select;
        readonly Action<string> report;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 50 };
        Thread worker;
        Session session;
        Regions regions;
        bool disposed;
        int interval;
        long retryAfter, last;
        string message;
        internal string CurrentStatus { get; private set; }
        internal Surface Window { get { return regions; } }
        bool Standalone { get { return owner is MainForm; } }

        internal HudPreview(Surface owner, Func<Target> select, Action<string> report)
        {
            this.owner = owner;
            this.select = select;
            this.report = report;
            timer.Tick += Poll;
            owner.Disposed += OwnerDisposed;
            owner.VisibleChanged += OwnerVisibilityChanged;
        }

        static long Now { get { return (long)(Stopwatch.GetTimestamp() * (1000.0 / Stopwatch.Frequency)); } }

        static string Unavailable(Target game)
        {
            if (game == null || game.Demo || !game.IsGame || !game.StillOwned) return "연결된 게임 창이 없습니다.";
            if (game.Minimized) return "최소화된 게임 창을 복구해 주세요.";
            if (game.Hidden) return "게임 창이 숨겨져 있습니다.";
            if (game.Hung) return "게임 창이 응답하지 않습니다.";
            return game.Valid ? null : "게임 창이 바뀌었습니다. 다시 연결해 주세요.";
        }

        internal void Start(int intervalMs)
        {
            if (disposed || owner.IsDisposed || owner.Disposing || (!Standalone && !owner.Visible)) return;
            intervalMs = Math.Max(100, Math.Min(1000, intervalMs));
            if (intervalMs != interval && regions != null) Clear("새 주기로 화면을 확인하고 있습니다.");
            interval = intervalMs;
            retryAfter = 0;
            if (regions == null)
            {
                regions = new Regions(owner);
                regions.Disposed += delegate {
                    Stop();
                    regions = null;
                    if (!disposed && owner.Visible && !owner.Disposing) report("화면 인식 테스트를 종료했습니다.");
                };
                if (Standalone && owner.WindowState == FormWindowState.Minimized) regions.PositionNearTray();
                // Keep the preview in Alt+Tab. The owner's events still control its lifetime.
                regions.Show();
            }
            timer.Start();
            Poll(this, EventArgs.Empty);
        }

        sealed class Sample : IDisposable
        {
            internal readonly long Stamp;
            internal readonly HudReading Reading;
            internal readonly Bitmap Image;
            internal readonly Diagram[] Diagrams;
            internal readonly Rectangle[] Scene;
            readonly Session source;
            internal HudSnapshot Snapshot;

            internal Sample(IntPtr pixels, int stride, int width, int height, long stamp,
                HudDetector detector, HudScene scenes)
                : this(pixels, stride, width, height, stamp, detector, scenes, null) { }

            internal Sample(IntPtr pixels, int stride, int width, int height, long stamp,
                HudDetector detector, HudScene scenes, Session source)
            {
                this.source = source;
                Stamp = stamp;
                var captured = DateTimeOffset.Now.AddMilliseconds(stamp - Now);
                bool center;
                var hud = detector.Read(pixels, stride, width, height, out center);
                Reading = scenes.Refine(hud, pixels, stride, width, height, detector.RecoveredBar);
                Scene = scenes.MatchedRegions;
                double markOffset = detector.BarOffsetY + (detector.UsedInnerBarEnds ? HudDetector.InnerBarRow : 0);
                Diagrams = hud == HudReading.NoHud || hud == HudReading.BarMissing ?
                    new[] { new Diagram(false, width, height, pixels, stride),
                            new Diagram(true, width, height, pixels, stride) } :
                    new[] { new Diagram(center, width, height, pixels, stride, markOffset, detector.UsedBarEnds) };

                // The next TryRead unmaps this texture. Preserve exactly the
                // displayed pixels, excluding row padding and preview markings.
                int length = checked(width * height);
                var data = source == null ? null : Interlocked.Exchange(ref source.Spare, null);
                if (data == null || data.Length != length) data = new int[length];
                if (stride == width * 4) Marshal.Copy(pixels, data, 0, length);
                else for (int y = 0; y < height; y++)
                    Marshal.Copy(IntPtr.Add(pixels, y * stride), data, y * width, width);
                // Record on the capture thread so even a frame superseded before
                // the next UI poll contributes to the displayed frame's history.
                var history = source == null ? new HudHistory(int.MaxValue) : source.History;
                history.Record(stamp, hud, Reading, Diagrams.Length == 2 ? (bool?)null : center);
                Snapshot = new HudSnapshot { Pixels = data, Width = width, Height = height,
                    Captured = captured, History = history.Copy(), BarOffsetY = detector.BarOffsetY,
                    UsedBarEnds = detector.UsedBarEnds, UsedInnerBarEnds = detector.UsedInnerBarEnds };

                double zoom = Math.Min(1, Math.Min(736.0 / width, 414.0 / height));
                Image = new Bitmap(Math.Max(1, (int)Math.Round(width * zoom)),
                    Math.Max(1, (int)Math.Round(height * zoom)), PixelFormat.Format32bppRgb);
                try
                {
                    using (var src = new Bitmap(width, height, stride, PixelFormat.Format32bppRgb, pixels))
                    using (var g = Graphics.FromImage(Image))
                        g.DrawImage(src, 0, 0, Image.Width, Image.Height);
                }
                catch { Image.Dispose(); throw; }
            }

            public void Dispose()
            {
                Image.Dispose();
                if (source != null && Snapshot != null)
                    Interlocked.Exchange(ref source.Spare, Snapshot.Pixels);
                Snapshot = null;
            }
        }

        sealed class Session
        {
            internal readonly Target Game;
            internal readonly int MaxAge;
            internal readonly HudHistory History;
            internal volatile string Error;
            internal int[] Spare;
            readonly int interval;
            volatile bool stopped;
            Sample latest;

            internal Session(Target game, int intervalMs)
            {
                Game = game;
                interval = intervalMs;
                MaxAge = Math.Max(1000, interval * 3);
                History = new HudHistory(MaxAge);
            }

            internal Sample Take()
            {
                lock (this)
                {
                    var result = latest;
                    latest = null;
                    return result;
                }
            }

            internal void Stop()
            {
                lock (this)
                {
                    stopped = true;
                    if (latest != null) latest.Dispose();
                    latest = null;
                    Monitor.Pulse(this);
                }
            }

            internal void Read()
            {
                try
                {
                    var detector = new HudDetector();
                    var scenes = new HudScene();
                    if (stopped || (Error = Unavailable(Game)) != null) return;
                    using (var capture = new HudCapture(Game.Window, Game.Pid, interval))
                    {
                        while (!stopped)
                        {
                            long start = Now, stamp;
                            IntPtr pixels;
                            int stride, width, height;
                            if ((Error = Unavailable(Game)) != null) return;
                            bool fresh = capture.TryRead(out pixels, out stride, out width, out height, out stamp)
                                && stamp <= Now + 50 && Now - stamp < MaxAge;
                            if (stopped) return;
                            Sample sample = fresh ? new Sample(pixels, stride, width, height, stamp, detector, scenes, this) : null;
                            lock (this)
                            {
                                if (stopped)
                                {
                                    if (sample != null) sample.Dispose();
                                    return;
                                }
                                if (sample != null)
                                {
                                    if (latest != null) latest.Dispose();
                                    latest = sample;
                                }
                                Monitor.Wait(this, fresh ? (int)Math.Max(1, start + interval - Now) : 25);
                            }
                        }
                    }
                }
                catch (Exception e) { Error = "화면 확인 재시도 중  ·  0x" + e.HResult.ToString("X8"); }
            }
        }

        void Poll(object sender, EventArgs args)
        {
            if (disposed || regions == null || regions.IsDisposed || owner.Disposing) return;
            if (!regions.Visible || regions.WindowState == FormWindowState.Minimized ||
                (!Standalone && owner.WindowState == FormWindowState.Minimized))
            {
                Clear("테스트 창을 복구하면 인식을 재개합니다.");
                return;
            }
            Target game = select();
            string issue = Unavailable(game);
            if (issue != null)
            {
                Clear(issue);
                return;
            }
            if (session != null && (session.Game.Window != game.Window || session.Game.Pid != game.Pid))
                Clear("바뀐 대상 창을 확인하고 있습니다.");
            if (session == null)
            {
                if (Now < retryAfter || worker != null && worker.IsAlive) return;
                Clear("게임 화면을 확인하고 있습니다.");
                last = Now;
                session = new Session(game, interval);
                worker = new Thread(session.Read) { IsBackground = true, Name = "KeyWindow HUD preview" };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
                return;
            }
            if (session.Error != null)
            {
                Clear(session.Error);
                retryAfter = Now + 1500;
                return;
            }
            Sample sample = session.Take();
            if (sample != null)
            {
                if (Now - sample.Stamp < session.MaxAge)
                {
                    last = sample.Stamp;
                    CurrentStatus = HudSettings.OsdStatus(sample.Reading);
                    regions.UpdateFrame(sample, interval);
                    Notify(regions.Result.Text);
                }
                else sample.Dispose();
            }
            if (Now - last >= session.MaxAge)
            {
                Clear("새 화면을 기다리고 있습니다.");
                retryAfter = Now + 500;
            }
        }

        void Notify(string text)
        {
            if (message == text) return;
            message = text;
            report(text);
        }

        void Clear(string reason)
        {
            StopSession();
            CurrentStatus = reason;
            regions.Clear(reason);
            Notify(reason);
        }

        void StopSession()
        {
            if (session != null) session.Stop();
            session = null;
        }

        void Stop()
        {
            timer.Stop();
            StopSession();
            message = null;
            CurrentStatus = null;
        }

        void CloseRegions()
        {
            Stop();
            if (regions != null) regions.Dispose();
            regions = null;
        }

        void OwnerDisposed(object sender, EventArgs args) { Dispose(); }
        void OwnerVisibilityChanged(object sender, EventArgs args) { if (!Standalone && !owner.Visible) CloseRegions(); }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.Disposed -= OwnerDisposed;
            owner.VisibleChanged -= OwnerVisibilityChanged;
            CloseRegions();
            timer.Dispose();
        }

        // Mirror HudDetector.Frame. Positions are relative to the active viewport,
        // with the clock anchored right and the lower HUD anchored left or center.
        sealed class Diagram
        {
            internal readonly bool Center;
            internal readonly Rectangle Client;
            internal readonly bool UsedBarEnds;
            internal readonly Rectangle[] Marks = new Rectangle[11];
            internal readonly Rectangle[] Crops = new Rectangle[4];
            internal readonly int[][] Data = new int[4][];

            internal Diagram(bool center, int width, int height, IntPtr pixels, int stride,
                double barOffsetY = 0, bool usedBarEnds = false)
            {
                Center = center;
                UsedBarEnds = usedBarEnds;
                Client = new Rectangle(0, 0, width, height);
                double active = Math.Min(height, width / 1.6), scale = active / 720;
                double inset = Math.Max(0, (width - 3 * active) / 2), top = (height - active) / 2;
                double left = center ? width * .5 - 640 * scale : inset;
                int x = center ? 535 : 254, y = center ? 669 : 670;
                // Clock search extent, potion, ornament, horse, stripe, six slot interiors.
                Marks[0] = new Rectangle(1213, 7, 31, 12);
                Marks[1] = new Rectangle(center ? 436 : 88, center ? 597 : 496, 22, 22);
                Marks[2] = center ? new Rectangle(415, 647, 42, 26) : new Rectangle(68, 652, 50, 28);
                int below = HudDetector.MountRadius(scale), above = below + (center ? 0 : 1);
                Marks[3] = new Rectangle(x - 15, HudDetector.MountTop(center) - above, 20, 20 + above + below);
                Marks[4] = new Rectangle(x - 13, y - 30, 239, 10);
                for (int i = 0; i < 6; i++) Marks[i + 5] = new Rectangle(x + 42 * i - 14, y - 14, 28, 28);
                for (int i = 0; i < Marks.Length; i++)
                {
                    Rectangle m = Marks[i];
                    double anchor = i == 0 ? width - inset - 1280 * scale : left;
                    double row = m.Y + (i == 4 ? barOffsetY : 0);
                    Marks[i] = Rectangle.Round(new RectangleF((float)(anchor + m.X * scale),
                        (float)(top + row * scale), (float)(m.Width * scale), (float)(m.Height * scale)));
                }
                for (int i = 0; i < Crops.Length; i++)
                {
                    Rectangle box = Marks[i];
                    if (i == 3) for (int j = 4; j < Marks.Length; j++) box = Rectangle.Union(box, Marks[j]);
                    int pad = Math.Max(2, (int)Math.Round(7 * scale));
                    box.Inflate(pad, pad);
                    Crops[i] = box = Rectangle.Intersect(Client, box);
                    if (pixels == IntPtr.Zero || box.Width <= 0 || box.Height <= 0) continue;
                    Data[i] = new int[box.Width * box.Height];
                    for (int row = 0; row < box.Height; row++)
                        Marshal.Copy(IntPtr.Add(pixels, (box.Y + row) * stride + box.X * 4),
                            Data[i], row * box.Width, box.Width);
                }
            }
        }

        sealed class Regions : Surface
        {
            internal readonly CaptionLabel Result;
            readonly CaptionLabel detail;
            readonly Map map;
            readonly HudSettingsDialog editor;
            readonly MainForm helper;
            readonly CaptionLabel saveStatus;
            readonly ActionControl save, open;
            bool saving;
            int maxAge;
            int count;

            protected override bool ShowWithoutActivation { get { return true; } }

            internal Regions(Surface parent)
            {
                editor = parent as HudSettingsDialog;
                helper = parent as MainForm;
                Name = "HudPreviewWindow";
                Text = "화면 인식 테스트 · KeyWindow";
                ShowInTaskbar = true;
                MinimizeBox = false;
                Rectangle work = Screen.FromControl(parent).WorkingArea;
                FitScreen(796, 662, work);
                StartPosition = FormStartPosition.Manual;
                int x = parent.Right + 8;
                if (x + Width > work.Right) x = parent.Left - Width - 8;
                if (x < work.Left) x = parent.Left + (parent.Width - Width) / 2;
                Location = WindowSession.Fit(new Point(x, parent.Top), Size, work);

                Result = Caption(this, "", 18, 6, 556, 30, Accent, 17, true);
                Result.Name = "HudResult";
                detail = Caption(this, "", 18, 36, 752, 24, Muted, 13);
                detail.Name = "HudDetail";
                map = new Map { Name = "HudImage", Bounds = Box(16, 69, 764, 527) };
                Controls.Add(map);
                var overlay = new OptionCheck { Name = "HudRegions", Text = "인식 영역 확인",
                    AccessibleName = "인식 영역 확인", Checked = true, Bounds = Box(637, 10, 143, 27) };
                overlay.CheckedChanged += delegate { map.Overlay = overlay.Checked; map.Invalidate(); };
                Controls.Add(overlay);
                saveStatus = Caption(this, "게임 화면과 인식 기록을 capture 폴더에 저장합니다.",
                    18, 607, 423, 38, Muted, 13);
                saveStatus.Name = "HudSaveStatus";
                save = ActionButton(this, "상태저장", 448, 608, 116, 36, SaveFrame);
                save.Name = "HudSave";
                save.SetColors(Primary, OnColor);
                save.Enabled = false;
                open = ActionButton(this, "폴더 열기", 572, 608, 105, 36, OpenFolder);
                open.Enabled = System.IO.Directory.Exists(HudSnapshot.Folder);
                CancelButton = ActionButton(this, "닫기", 685, 608, 95, 36, delegate { Close(); });
            }

            void OpenFolder(object sender, EventArgs args)
            {
                if (!System.IO.Directory.Exists(HudSnapshot.Folder))
                {
                    open.Enabled = false;
                    ShowResult("저장 폴더가 없습니다. 상태저장을 누르면 생성됩니다.", Amber);
                    return;
                }
                try
                {
                    using (Process.Start(new ProcessStartInfo(HudSnapshot.Folder) { UseShellExecute = true })) { }
                }
                catch (Exception e) { ShowResult("폴더 열기 실패  ·  " + e.Message, Amber); }
            }

            void ShowResult(string text, Tone tone)
            {
                saveStatus.Text = text;
                saveStatus.SetTone(tone);
            }

            void SaveFrame(object sender, EventArgs args)
            {
                Sample current = map.Current;
                if (saving || current == null || current.Snapshot == null) return;
                if (Now - current.Stamp >= maxAge)
                {
                    save.Enabled = false;
                    ShowResult("화면이 갱신되면 상태저장을 다시 눌러 주세요.", Amber);
                    return;
                }
                HudSnapshot snapshot = current.Snapshot;
                current.Snapshot = null; // The writer now owns this buffer.
                snapshot.Requested = DateTimeOffset.Now;
                snapshot.Overlay = map.Overlay;
                saving = true;
                save.Enabled = false;
                ShowResult("게임 화면과 인식 기록을 저장하고 있습니다.", Muted);
                try
                {
                    // Finish this explicit save even if the preview closes.
                    new Thread(() => WriteFrame(snapshot)) { Name = "KeyWindow snapshot" }.Start();
                }
                catch (Exception e) { current.Snapshot = snapshot; FinishSave(null, e.Message); }
            }

            void WriteFrame(HudSnapshot snapshot)
            {
                string name = null, error = null;
                try { name = snapshot.Save(HudSnapshot.Folder); }
                catch (Exception e) { error = e.Message; }
                try { BeginInvoke(new Action(() => FinishSave(name, error))); }
                catch (InvalidOperationException) { } // The preview was closed during the save.
            }

            void FinishSave(string name, string error)
            {
                if (IsDisposed || Disposing) return;
                saving = false;
                save.Enabled = map.Current != null && map.Current.Snapshot != null && Now - map.Current.Stamp < maxAge;
                if (error != null) ShowResult("저장 실패  ·  " + error, Amber);
                else
                {
                    open.Enabled = true;
                    ShowResult(@"저장 완료  ·  capture\" + name, Accent);
                }
            }

            internal void Clear(string reason)
            {
                if (Result.Text == reason && map.Current == null) return;
                Result.Text = reason;
                detail.Text = "왼쪽·가운데 HUD의 인식 위치 예시입니다.";
                Controls["HudRegions"].Enabled = false;
                save.Enabled = false;
                map.Replace(null);
            }

            internal void UpdateFrame(Sample sample, int interval)
            {
                var diagrams = sample.Diagrams;
                var client = diagrams[0].Client;
                string layout = diagrams.Length == 2 ? "배치 미확인" : diagrams[0].Center ? "가운데 HUD" : "왼쪽 HUD";
                map.Replace(sample);
                Controls["HudRegions"].Enabled = true;
                Result.Text = "인식 결과  ·  " + HudSettings.Describe(sample.Reading);
                detail.Text = client.Width + " × " + client.Height + "  ·  " + layout +
                    "  ·  " + interval + " ms 주기  ·  " + (++count) + "회";
                sample.Snapshot.PreviewMs = interval;
                sample.Snapshot.FrameNumber = count;
                sample.Snapshot.Settings = helper != null ? helper.hudSettings : editor == null ? null : editor.Settings;
                sample.Snapshot.InputStatus = helper != null ? helper.PreviewInputStatus() :
                    editor != null && editor.InputStatus != null ? editor.InputStatus() : null;
                maxAge = Math.Max(1000, interval * 3);
                save.Enabled = !saving;
            }
        }

        sealed class Map : Control, IThemed
        {
            static readonly Diagram[] Examples = { new Diagram(false, 1280, 720, IntPtr.Zero, 0),
                new Diagram(true, 1280, 720, IntPtr.Zero, 0) };
            static readonly Color Blue = Color.FromArgb(98, 204, 255);
            static readonly Color Gold = Color.FromArgb(255, 178, 85);
            static readonly Color Green = Color.FromArgb(115, 233, 171);
            static readonly string[] Names = { "시계", "물약", "구슬 장식", "탈것 표시", "스킬바 상단 띠", "스킬 6칸" };
            internal Sample Current { get; private set; }
            internal bool Overlay = true;

            internal Map()
            {
                AccessibleName = "게임 화면 및 HUD 확대";
                DoubleBuffered = true;
                ApplyTheme();
            }
            public void ApplyTheme() { BackColor = Surface.Block.Value; Invalidate(); }

            internal void Replace(Sample next)
            {
                if (Current != null) Current.Dispose();
                Current = next;
                Invalidate();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && Current != null) { Current.Dispose(); Current = null; }
                base.Dispose(disposing);
            }

            void Label(Graphics g, string text, int x, int y, int w, int color = -1)
            {
                if (color >= 0)
                {
                    using (var brush = new SolidBrush(MarkColor(color)))
                        g.FillRectangle(brush, Surface.Box(x, y + 8, 8, 8));
                    x += 12;
                    w -= 12;
                }
                TextRenderer.DrawText(g, text, Font, Surface.Box(x, y, w, 24), Surface.Ink.Value,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                if (Current == null)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        int y = 13 + 254 * i;
                        var d = Examples[i];
                        Label(g, d.Center ? "가운데 HUD 예시" : "왼쪽 HUD 예시", 14, y, 288);
                        Draw(g, d, Surface.Box(14, y + 30, 350, 197), -1);
                        for (int j = 0; j < 3; j++)
                        {
                            Label(g, Names[j], 384 + j * 123, y, 120, j);
                            Draw(g, d, Surface.Box(384 + j * 123, y + 30, 115, 65), j);
                            Label(g, Names[j + 3], 384 + j * 123, y + 106, 121, j + 3);
                        }
                        Draw(g, d, Surface.Box(384, y + 136, 361, 91), 3);
                    }
                    return;
                }
                var diagrams = Current.Diagrams;
                if (Current.Scene != null)
                {
                    Draw(g, diagrams[0], Surface.Box(14, 12, 736, 414), -1);
                    for (int i = 0; i < 2; i++)
                    {
                        Label(g, HudSettings.Describe(Current.Reading) + "  ·  인식 영역 " + (i + 1),
                            14 + 372 * i, 431, 360, 4);
                        DrawSceneDetail(g, diagrams[0].Client, Current.Scene[i], Surface.Box(14 + 372 * i, 458, 364, 57));
                    }
                    return;
                }
                foreach (var d in diagrams) Draw(g, d, Surface.Box(14, 12, 736, 414), -1);
                if (diagrams.Length == 2)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Label(g, i == 0 ? "왼쪽 스킬바 위치" : "가운데 스킬바 위치", 14 + 372 * i, 431, 360);
                        Draw(g, diagrams[i], Surface.Box(14 + 372 * i, 458, 364, 57), 3);
                    }
                    return;
                }
                for (int i = 0; i < 3; i++)
                {
                    Label(g, Names[i], 14 + i * 122, 431, 120, i);
                    Draw(g, diagrams[0], Surface.Box(14 + i * 122, 458, 114, 57), i);
                    Label(g, Names[i + 3], 380 + i * 124, 431, 124, i + 3);
                }
                Draw(g, diagrams[0], Surface.Box(380, 458, 370, 57), 3);
            }

            static Color MarkColor(int i) { return i == 3 ? Gold : i == 4 ? Green : Blue; }

            void DrawSceneDetail(Graphics g, Rectangle client, Rectangle region, Rectangle area)
            {
                float sx = (float)Current.Image.Width / client.Width, sy = (float)Current.Image.Height / client.Height;
                var source = new RectangleF(region.X * sx, region.Y * sy, region.Width * sx, region.Height * sy);
                if (source.Width <= 0 || source.Height <= 0) return;
                float scale = Math.Min(area.Width / source.Width, area.Height / source.Height);
                float w = source.Width * scale, h = source.Height * scale;
                using (var fill = new SolidBrush(Color.FromArgb(26, 34, 44))) g.FillRectangle(fill, area);
                g.DrawImage(Current.Image, new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h),
                    source, GraphicsUnit.Pixel);
            }

            void Draw(Graphics g, Diagram diagram, Rectangle area, int part)
            {
                Rectangle source = part < 0 ? diagram.Client : diagram.Crops[part];
                if (source.Width < 1 || source.Height < 1) return;
                float scale = Math.Min((float)area.Width / source.Width, (float)area.Height / source.Height);
                var target = new RectangleF(area.X + (area.Width - source.Width * scale) / 2,
                    area.Y + (area.Height - source.Height * scale) / 2, source.Width * scale, source.Height * scale);
                bool live = part < 0 && Current != null;
                if (!live || diagram == Current.Diagrams[0])
                {
                    using (var fill = new SolidBrush(Color.FromArgb(26, 34, 44))) g.FillRectangle(fill, area);
                    if (live) g.DrawImage(Current.Image, target);
                }
                if (live && !Overlay) return;
                if (live && Current.Scene != null)
                {
                    using (var pen = new Pen(Green, 2))
                        foreach (var r in Current.Scene)
                            g.DrawRectangle(pen, target.X + r.X * scale, target.Y + r.Y * scale, r.Width * scale, r.Height * scale);
                    return;
                }
                if (part >= 0 && diagram.Data[part] != null)
                {
                    var pinned = GCHandle.Alloc(diagram.Data[part], GCHandleType.Pinned);
                    try
                    {
                        using (var image = new Bitmap(source.Width, source.Height, source.Width * 4,
                            PixelFormat.Format32bppRgb, pinned.AddrOfPinnedObject())) g.DrawImage(image, target);
                    }
                    finally { pinned.Free(); }
                }
                for (int i = diagram.Marks.Length - 1; i >= 0; i--)
                {
                    if (part >= 0 && Math.Min(i, 3) != part) continue;
                    var box = diagram.Marks[i];
                    float x = target.X + (box.X - source.X) * scale, y = target.Y + (box.Y - source.Y) * scale;
                    using (var pen = new Pen(MarkColor(i), 1.5f))
                    {
                        if (i == 4 && diagram.UsedBarEnds)
                        {
                            float w = box.Width * scale * HudDetector.BarEndWidth / 239;
                            float h = box.Height * scale * HudDetector.BarEndHeight / 10;
                            g.DrawRectangle(pen, x, y, w, h);
                            g.DrawRectangle(pen, x + box.Width * scale - w, y, w, h);
                        }
                        else g.DrawRectangle(pen, x, y, box.Width * scale, box.Height * scale);
                    }
                    if (part == 3 && i >= 5 && diagram.Data[part] == null)
                        TextRenderer.DrawText(g, (i - 4).ToString(), Font, Rectangle.Round(
                            new RectangleF(x, y, box.Width * scale, box.Height * scale)), Color.White,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                    if (part < 0 && !live && (i == 0 || i == 1 || i == 4))
                    {
                        string label = i == 0 ? "시계" : i == 1 ? "물약" : "스킬바";
                        float ax = x + box.Width * scale / 2;
                        float line = y + (i == 0 ? 24 : i == 1 ? -40 : -20);
                        float end = ax + (i == 0 ? -24 : 16);
                        using (var pen = new Pen(MarkColor(i)))
                            g.DrawLines(pen, new[] { new PointF(ax, y), new PointF(ax, line), new PointF(end, line) });
                        TextRenderer.DrawText(g, label, Font, new Point((int)end + (i == 0 ? -37 : 2),
                            (int)line - Font.Height / 2), Color.White);
                    }
                }
            }
        }
    }
}

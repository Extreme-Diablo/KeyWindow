using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed class ActionControl : Button,IThemed
    {
        Tone fill=Surface.Edge,ink=Surface.Ink;
        internal void SetColors(Tone background,Tone text)
        {
            fill=background;
            ink=text;
            ApplyTheme();
        }
        public void ApplyTheme()
        {
            BackColor=fill.Value;
            ForeColor=ink.Value;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(Surface.Inactive.Value);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Surface.Subdued.Value,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class CaptionLabel : Label,IThemed
    {
        Tone tone;
        internal void SetTone(Tone value){ tone=value; ApplyTheme(); }
        public void ApplyTheme(){ ForeColor=tone.Value; }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Enabled){base.OnPaint(e);return;}
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Surface.Subdued.Value,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
    internal partial class Surface : Form
    {
        protected static readonly Icon AppIcon=ReadIcon();

        static Icon ReadIcon()
        {
            using(var stream=typeof(Surface).Assembly.GetManifestResourceStream("KeyWindow.ico"))
                return stream==null ? null : new Icon(stream,32,32);
        }

        protected Surface()
        {
            BackColor=Back.Value;
            ForeColor=Ink.Value;
            AutoScaleMode=AutoScaleMode.None;
            Font=FontAt(14,false);
            StartPosition=FormStartPosition.CenterScreen;
            MaximizeBox=false;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            AutoScroll=true;
            MinimizeBox=true;
            Icon=AppIcon;
            ShowIcon=AppIcon!=null;
            DoubleBuffered=true;
        }
        // Scale only the helper's design coordinates. Game coordinates stay in physical pixels.
        const float LayoutScale=0.90f;
        internal static int Px(int size){return (int)Math.Round(size*LayoutScale);}
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        internal void RaiseWithoutActivation()
        {
            // Reopening a tool must not redirect game input or leave it permanently on top.
            const uint noSize=1,noMove=2,noActivate=0x10,noOwnerZOrder=0x200;
            SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,noSize|noMove|noActivate|noOwnerZOrder);
        }
        internal void PositionNearTray()
        {
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            StartPosition=FormStartPosition.Manual;
            Location=WindowSession.Fit(new Point(area.Right-Width-12,area.Bottom-Height-12),Size,area);
        }
        internal static Rectangle Box(int x,int y,int w,int h)
        {
            return Rectangle.FromLTRB(Px(x),Px(y),Px(x+w),Px(y+h));
        }
        internal static Font FontAt(int size, bool bold)
        {
            return new Font("Malgun Gothic", size*LayoutScale, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        }
        protected static string KeyName(Keys k)
        {
            return Profile.KeyName(k);
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int length);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyTitleBar();
        }
        void ApplyTitleBar()
        {
            if(!IsHandleCreated || Environment.OSVersion.Version.Major<6)return;
            int on=Dark ? 1 : 0;
            if(DwmSetWindowAttribute(Handle,20,ref on,4)!=0)
                DwmSetWindowAttribute(Handle,19,ref on,4);
        }
        protected void FitScreen(int width,int height,Rectangle? workingArea=null)
        {
            width=Px(width);
            height=Px(height);
            Rectangle area=workingArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize=new Size(Math.Min(width,area.Width-24),Math.Min(height,area.Height-48));
            if(ClientSize.Height<height && ClientSize.Width+24<area.Width)
                ClientSize=new Size(ClientSize.Width+SystemInformation.VerticalScrollBarWidth,ClientSize.Height);
            AutoScrollMinSize=new Size(width,height);
        }
        internal static CaptionLabel Caption(Control parent, string text, int x, int y, int w, int h, Tone color, int size=14, bool bold=false)
        {
            var label=new CaptionLabel { Text=text, Bounds=Box(x,y,w,h),
                TextAlign=ContentAlignment.MiddleLeft, Font=FontAt(size,bold), UseMnemonic=false, AutoEllipsis=true };
            label.SetTone(color);
            parent.Controls.Add(label);
            return label;
        }
        internal static ActionControl ActionButton(Control owner,string name,int x,int y,int w,int h,EventHandler handler)
        {
            var button = new ActionControl { Text=name, Bounds=Box(x,y,w,h), Font=FontAt(13,false),
                FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand, UseVisualStyleBackColor=false };
            button.ApplyTheme();
            button.FlatAppearance.BorderSize=0;
            button.Click+=handler;
            owner.Controls.Add(button);
            return button;
        }
    }

    internal sealed class ReceiverForm : Surface
    {
        sealed class SequencePanel : Panel,IThemed
        {
            public SequencePanel(){ApplyTheme();}
            public void ApplyTheme(){BackColor=Block.Value;}
        }
        readonly Label held, last, count, recent, hint;
        readonly CaptionLabel[] trigger=new CaptionLabel[4],preview=new CaptionLabel[4],status=new CaptionLabel[4];
        readonly Queue<Keys> history=new Queue<Keys>();
        Profile displayed;
        KeySequence[] sequences;
        readonly HashSet<Keys> pressed=new HashSet<Keys>();
        int hits;
        protected override bool ShowWithoutActivation { get { return true; } }
        public ReceiverForm()
        {
            Text="테스트";
            ShowInTaskbar=true;
            FitScreen(480,462);
            Caption(this,"누르고 있는 키",18,12,210,25,Muted,14,true);
            count=Caption(this,"누름  0회",244,12,218,25,Ink,15,true);
            count.TextAlign=ContentAlignment.MiddleRight;
            held=Caption(this,"—",16,37,448,43,Accent,27,true);
            last=Caption(this,"키 입력 대기 중",18,80,444,24,Muted);
            Caption(this,"최근 입력",18,107,73,24,Muted,13);
            recent=Caption(this,"—",93,107,369,24,Ink,14,true);
            Caption(this,"연속 키",18,145,82,26,Ink,16,true);
            hint=Caption(this,"",100,145,362,26,Muted,13);
            hint.TextAlign=ContentAlignment.MiddleRight;
            for(int i=0;i<trigger.Length;i++){
                var row=new SequencePanel{Bounds=Box(16,178+61*i,448,56)};
                Controls.Add(row);
                trigger[i]=Caption(row,"",12,3,112,25,Ink,15,true);
                status[i]=Caption(row,"",126,3,310,25,Muted,14,true);
                status[i].TextAlign=ContentAlignment.MiddleRight;
                preview[i]=Caption(row,"",12,28,424,25,Muted,14);
            }
            Caption(this,"테스트 중에는 게임으로 키를 보내지 않습니다.",18,424,444,28,Muted,13);
        }
        internal void ShowSequences(Profile profile,Engine engine,long now)
        {
            // A successful editor change creates a new profile. Keep the previews
            // stable between timer ticks, including while a countdown is running.
            if(displayed!=profile || sequences==null){
                displayed=profile;
                sequences=profile==null ? new KeySequence[trigger.Length] : profile.SequenceRows();
                hint.Text=profile==null ? "메인 창의 설정을 확인하세요." :
                    profile.Sequences.Count==0 ? "메인 창에서 실행 키와 순서를 지정하세요." :
                    "실행 키를 누르면 반복하고 다시 누르면 멈춥니다.";
                for(int i=0;i<sequences.Length;i++){
                    var s=sequences[i];
                    bool enabled=s!=null && s.Type==0;
                    trigger[i].Text=s==null ? "연속 키 "+(i+1) : KeyName(s.Trigger);
                    trigger[i].SetTone(enabled ? Ink : Subdued);
                    preview[i].Text=s==null ? "—" : SequenceDialog.Preview(s.Steps);
                    preview[i].SetTone(enabled ? Ink : Subdued);
                }
            }
            for(int i=0;i<sequences.Length;i++){
                var s=sequences[i];
                var progress=engine==null ? null : engine.Progress(s,now);
                if(!progress.HasValue){
                    status[i].Text=s==null ? "미지정" : s.Type==0 ? "준비" : "해제";
                    status[i].SetTone(s!=null && s.Type==0 ? Accent : Subdued);
                    continue;
                }
                var p=progress.Value;
                string key=KeyName(s.Steps[p.Index].Key);
                string step=(p.Index+1)+"/"+s.Steps.Count+"  "+key;
                string action=p.Down ? step+" 누름" : "다음 "+step+"  ·  "+p.RemainingMs+" ms 대기";
                status[i].Text=(p.Paused ? "일시정지" : "반복 중")+"   "+action;
                status[i].SetTone(p.Paused ? Amber : Accent);
            }
        }
        protected override void WndProc(ref Message m)
        {
            var button=MouseMessage.Decode(m);
            if ((m.Msg==0x100 || m.Msg==0x101 || button!=null) && held!=null)
            {
                Keys key=button==null ? (Keys)m.WParam.ToInt32() : button.Key;
                bool down=button==null ? m.Msg==0x100 : m.Msg==button.Down;
                if (down) {
                    pressed.Add(key); hits++;
                    if(history.Count==8)history.Dequeue();
                    history.Enqueue(key);
                    recent.Text=string.Join("  →  ",history.Select(KeyName));
                } else pressed.Remove(key);
                held.Text=pressed.Count==0 ? "—" : string.Join("   ", pressed.OrderBy(k=>k).Select(KeyName));
                count.Text="누름  "+hits+"회";
                last.Text=DateTime.Now.ToString("HH:mm:ss.fff")+"     "+KeyName(key)+(down ? "  누름" : "  뗌");
                m.Result=button!=null && button.Identifier!=0 ? new IntPtr(1) : IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }

    // Keep the first eight methods in the native ITaskbarList3 vtable order.
    [ComImport,Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr window);
        void DeleteTab(IntPtr window);
        void ActivateTab(IntPtr window);
        void SetActiveAlt(IntPtr window);
        void MarkFullscreenWindow(IntPtr window,[MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr window,ulong completed,ulong total);
        void SetProgressState(IntPtr window,int flags);
    }

    internal sealed partial class MainForm : Surface
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [StructLayout(LayoutKind.Sequential)]
        struct FlashInfo
        {
            internal uint size;
            internal IntPtr window;
            internal uint flags,count,timeout;
        }
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FlashInfo info);
        static readonly int taskbarCreated=RegisterWindowMessage("TaskbarButtonCreated");
        static readonly Color StopColor=Color.FromArgb(159,72,47);
        const int Red=4,Yellow=8; // TBPF_ERROR and TBPF_PAUSED are the shell's color selectors.
        internal int TaskbarState { get { return !Active ? 0 : paused ? Yellow : Red; } }
        int displayedState;
        Target coloredGame;
        bool gameHighlighted,helperMinimized,gameParked,gameNative;
        long taskbarRefreshAt;
        bool taskbarReady;
        ITaskbarList3 taskbar;
        Icon runningIcon,pausedIcon;

        void HighlightTab(IntPtr window,bool running)
        {
            if(!IsHandleCreated || !taskbarReady)return;
            // A single tray notification leaves the *whole* inactive button highlighted.
            // Do not flash continuously or touch the foreground window.
            var info=new FlashInfo{size=(uint)Marshal.SizeOf(typeof(FlashInfo)),window=window,
                flags=running ? 2u : 0u,count=running ? 1u : 0u,timeout=250};
            FlashWindowEx(ref info);
        }
        void QueueTaskbarRefresh()
        {
            // Explorer can clear both buttons at the end of a transition. Coalesce
            // the related events, then reapply the current state once, not on every tick.
            if(taskbarReady && TaskbarState!=0 && !Disposing && !IsDisposed)
                taskbarRefreshAt=clock.ElapsedMilliseconds+400;
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            QueueTaskbarRefresh();
        }

        static Icon StatusIcon(bool pause,bool unbound=false)
        {
            if(AppIcon==null)return null;
            using(var bitmap=AppIcon.ToBitmap()){
                for(int y=0;y<bitmap.Height;y++)
                    for(int x=0;x<bitmap.Width;x++){
                        var c=bitmap.GetPixel(x,y);
                        if(c.A==0)continue;
                        if(unbound){
                            int gray=(c.R*30+c.G*59+c.B*11)/100;
                            bitmap.SetPixel(x,y,Color.FromArgb(c.A,gray,gray,gray));
                        }else if(pause){
                            bool bar=y>=8 && y<23 && ((x>=10 && x<14) || (x>=18 && x<22));
                            bitmap.SetPixel(x,y,Color.FromArgb(c.A,bar ? Color.FromArgb(66,43,0) : Color.FromArgb(255,197,55)));
                        }else if(c.B>c.R || c.R<100){
                            int light=Math.Max(-28,Math.Min(90,c.B-58));
                            bitmap.SetPixel(x,y,Color.FromArgb(c.A,StopColor.R+light,StopColor.G+light,StopColor.B+light));
                        }
                    }
                var handle=bitmap.GetHicon();
                try { using(var icon=Icon.FromHandle(handle))return (Icon)icon.Clone(); }
                finally { DestroyIcon(handle); }
            }
        }
        void ReleaseTaskbar()
        {
            if(taskbar!=null){Marshal.ReleaseComObject(taskbar);taskbar=null;}
        }
        void ClearHighlight(IntPtr window)
        {
            // FLASHW_STOP alone can leave the old background and cached icon in
            // Explorer. ActivateTab refreshes the taskbar item without moving focus.
            HighlightTab(window,false);
            if(taskbar!=null)taskbar.ActivateTab(window);
        }
        void ClearGameTab()
        {
            var old=coloredGame;
            coloredGame=null;
            if(old==null || !old.StillOwned)return;
            if(gameHighlighted && !old.Foreground)ClearHighlight(old.Window);
            if(taskbar!=null)taskbar.SetProgressState(old.Window,0);
            gameHighlighted=false;
        }
        void SetTabProgress(IntPtr window,int state)
        {
            if(state!=0)taskbar.SetProgressValue(window,100,100);
            taskbar.SetProgressState(window,state);
        }
        void UpdateTaskbar(bool force=false)
        {
            int next=TaskbarState;
            if(gameParked!=parking.Parked || gameNative!=parking.Native){
                gameParked=parking.Parked;
                gameNative=parking.Native;
                QueueTaskbarRefresh();
            }
            if(next==0 || force)taskbarRefreshAt=0;
            else if(next==Red && displayedState!=Red)QueueTaskbarRefresh();
            var gameTab=next!=0 && target!=null && target.IsGame && !target.Demo && target.StillOwned ? target : null;
            bool highlight=gameTab!=null && next==Red && !gameTab.Foreground;
            bool clear=displayedState==Red && next!=Red;
            try{
                if(!force && displayedState==next && coloredGame==gameTab){
                    if(highlight && !gameHighlighted)HighlightTab(gameTab.Window,true);
                    gameHighlighted=highlight;
                    return;
                }
                displayedState=next;
                if(coloredGame!=gameTab)ClearGameTab();
                if(next==Red && runningIcon==null)runningIcon=StatusIcon(false);
                if(next==Yellow && pausedIcon==null)pausedIcon=StatusIcon(true);
                if(clear && IsHandleCreated)ClearHighlight(Handle);
                Icon=next==Red ? runningIcon : next==Yellow ? pausedIcon : AppIcon;
                if(!taskbarReady || !IsHandleCreated)return;
                if(taskbar==null && next==0)return;
                if(taskbar==null){
                    var type=Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090"));
                    taskbar=(ITaskbarList3)Activator.CreateInstance(type);
                    taskbar.HrInit();
                }
                SetTabProgress(Handle,next);
                // The helper may still report ContainsFocus while another application
                // owns the foreground. Apply attention after the shell's progress update.
                if(next==Red && (helperMinimized || Target.GetForegroundWindow()!=Handle))
                    HighlightTab(Handle,true);
                if(gameTab!=null && gameTab.StillOwned){
                    coloredGame=gameTab;
                    if(clear && gameHighlighted && !gameTab.Foreground)ClearHighlight(gameTab.Window);
                    SetTabProgress(gameTab.Window,next);
                    if(highlight)HighlightTab(gameTab.Window,true);
                    gameHighlighted=highlight;
                }
            }catch(Exception e){
                // Explorer can be unavailable or restarting. Never interrupt input for a display failure.
                ReleaseTaskbar();
                activity.Write("작업 표시줄",e.Message);
            }
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_SIZE=5, SIZE_MINIMIZED=1;
            const int WM_SETTINGCHANGE=0x001A, WM_THEMECHANGED=0x031A;
            if(m.Msg==WM_SIZE && !Disposing && !IsDisposed){
                bool minimized=m.WParam.ToInt64()==SIZE_MINIMIZED;
                if(helperMinimized!=minimized){
                    helperMinimized=minimized;
                    // WM_SIZE precedes the choice of the next active window, including
                    // minimization from the taskbar without a system menu command.
                    if(minimized && parking.BeginHelperMinimize()){
                        BeginInvoke(new Action(delegate{
                            if(!parking.EndHelperMinimize())
                                activity.Write("게임 창","자동 선택 제외 해제 실패 · 복구 시 재시도");
                        }));
                    }
                    QueueTaskbarRefresh();
                }
            }
            base.WndProc(ref m);
            if((m.Msg==WM_SETTINGCHANGE || m.Msg==WM_THEMECHANGED) && !Disposing && !IsDisposed &&
                style!=null && style.SelectedIndex==(int)AppStyle.System)
                SetStylePreference(AppStyle.System,SystemDark);
            if(taskbarCreated!=0 && m.Msg==taskbarCreated && !IsDisposed){
                ReleaseTaskbar();
                taskbarReady=true;
                UpdateTaskbar(true);
            }
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            parking.EndHelperMinimize();
            try{ClearGameTab();}catch(COMException){ }
            taskbarRefreshAt=0;
            taskbarReady=false;
            ReleaseTaskbar();
            base.OnHandleDestroyed(e);
        }
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vkey);
        readonly HashSet<Keys> ignoredButtons=new HashSet<Keys>();
        readonly HashSet<Keys> heldPauseButtons=new HashSet<Keys>();
        internal bool SampleButton(Keys key,bool down,bool? inside=null)
        {
            if(!down){
                ignoredButtons.Remove(key);
                heldPauseButtons.Remove(key);
                return false;
            }
            // Once a pause starts inside the target, only button-up or a context
            // change ends the hold. A cursor hit test can fail during a drag.
            if(heldPauseButtons.Contains(key))return true;
            // A drag across the client edge must never appear to be a new click.
            if(ignoredButtons.Contains(key))return false;
            if(!sampled || !previousForeground || !(inside ?? AimSession.CursorInTarget(target))){
                ignoredButtons.Add(key);
                return false;
            }
            if(Active && profile.Pauses.Contains(key))heldPauseButtons.Add(key);
            return true;
        }
        bool Held(Keys k)
        {
            if(!Profile.IsMouse(k))return GetAsyncKeyState((int)k)<0;
            // GetAsyncKeyState reports physical buttons. Match the logical button
            // captured by WinForms even on a left-handed mouse configuration.
            var physical=k;
            if((k==Keys.LButton || k==Keys.RButton) && SystemInformation.MouseButtonsSwapped)
                physical=k==Keys.LButton ? Keys.RButton : Keys.LButton;
            return SampleButton(k,GetAsyncKeyState((int)physical)<0);
        }
        const int PauseResumeDelayMs=150;
        bool pauseKeysDown;
        long pauseResumeAt;
        void ResetPauseKeys()
        {
            heldPauseButtons.Clear();
            pauseKeysDown=false;
            pauseResumeAt=0;
        }
        bool SamplePauseKeys(bool foreground,Func<Keys,bool> held,long now)
        {
            if(!foreground){
                ResetPauseKeys();
                return false;
            }
            // Poll every button even while another key is held so its drag state stays current.
            bool down=false;
            foreach(var key in profile.Pauses)down|=held(key);
            if(!Active)return down;
            if(pauseKeysDown && !down)pauseResumeAt=now+PauseResumeDelayMs;
            pauseKeysDown=down;
            return down || now<pauseResumeAt;
        }
        readonly Stopwatch clock=Stopwatch.StartNew();
        readonly Timer timer=new Timer();
        readonly ToolTip tip=new ToolTip{InitialDelay=300,AutoPopDelay=12000};
        readonly Panel editor;
        readonly KeyField start;
        readonly KeyField[] extraStarts=new KeyField[4];
        readonly KeyField[] stops=new KeyField[12],pauses=new KeyField[5],triggers=new KeyField[4];
        readonly RuleRow[] rules=new RuleRow[9];
        readonly Choice[] modes=new Choice[4];
        readonly List<SequenceStep>[] steps=new List<SequenceStep>[4];
        readonly ActionControl[] previews=new ActionControl[4];
        readonly CheckBox random,autoPark;
        readonly ActionControl parkToggle;
        readonly Label parkStatus;
        readonly AimSession.Parking parking=new AimSession.Parking();
        bool keepVisible,showingRestore;
        string parkingError;
        readonly Choice window,parkMode,style;
        readonly ActionControl fresh,load,recent,save,saveAs,game,demo,run,hudButton;
        readonly List<string> recentFiles=new List<string>();
        readonly ContextMenuStrip recentMenu=new ContextMenuStrip{ShowImageMargin=false,ShowItemToolTips=true,
            Renderer=new RecentMenuRenderer()};
        readonly CaptionLabel state,meter,modified;
        readonly HashSet<Keys> pressed=new HashSet<Keys>();
        Profile profile;
        string savedSettings;
        Target target,savedGame;
        Engine engine;
        internal HudSettings hudSettings=new HudSettings();
        internal Func<IntPtr,uint,IHudMonitor> OpenHud;
        GameDisplay runDisplay;
        ReceiverForm receiver;
        AimSession aim;
        bool busy,paused,dirty,painting,valid,previousForeground,sampled;
        readonly string statePath;
        readonly ActivityLog activity;
        readonly Func<string,Target> gameFinder;
        const int LookupInterval=2000;
        long nextLookup;
        string lookupProblem;
        const int DesignWidth=660, DesignHeight=708;
        string path,folder,invalid,lastIni;
        long checkTargetAt;
        string notice;
        bool noticeError,showNotice;
        bool Active {get{return engine!=null && engine.Running;}}
        public MainForm() : this(null) {}
        internal MainForm(string statePath) : this(statePath,null) {}
        internal MainForm(string statePath,Func<string,Target> startupFinder)
        {
            this.statePath=statePath;
            OpenHud=(handle,pid)=>new HudMonitor(handle,pid,hudSettings);
            gameFinder=startupFinder;
            activity=new ActivityLog(statePath);
            activity.Write("앱 시작","KeyWindow "+Application.ProductVersion);
            SuspendLayout();
            FitScreen(DesignWidth,DesignHeight);
            editor=new Panel{Bounds=Box(0,0,DesignWidth,623)};
            Controls.Add(editor);
            var g=new Frame(editor,"시작 키",14,6,106,149);
            start=KeyInput(g,"시작 키 1",12,24,82,21);
            for(int i=0;i<extraStarts.Length;i++)extraStarts[i]=KeyInput(g,"시작 키 "+(i+2),12,47+i*23,82,21);
            g=new Frame(editor,"종료 키",14,160,106,307);
            for(int i=0;i<stops.Length;i++)stops[i]=KeyInput(g,"종료 키 "+(i+1),12,24+i*23,82,21);
            g=new Frame(editor,"잠시 멈춤 키",14,472,106,148);
            for(int i=0;i<pauses.Length;i++)pauses[i]=KeyInput(g,"잠시 멈춤 키 "+(i+1),12,24+i*23,82,21);
            g=new Frame(editor,"동작 키  (체크한 키는 잠시 멈춤 키를 놓은 뒤 "+PauseResumeDelayMs+"ms 더 대기)",130,6,516,323);
            Header(g,"멈춤",7,37);Header(g,"동작 키",46,72);Header(g,"동작 타입",126,123);
            Header(g,"반복(ms)",258,76);Header(g,"랜덤(ms)",342,76);Header(g,"지연(ms)",426,76);
            for(int i=0;i<rules.Length;i++){
                rules[i]=new RuleRow(g,i,Changed);
                HelpKey(rules[i].Key);
                tip.SetToolTip(rules[i].Pause,"잠시 멈춤 키를 모두 놓은 뒤 "+PauseResumeDelayMs+"ms 동안 더 멈춥니다.\n다시 누르면 마지막으로 놓은 시점부터 기다립니다.");
                tip.SetToolTip(rules[i].Delay,"시작 또는 일시정지 해제 후 첫 입력까지 기다리는 시간입니다.\n잠시 멈춤 키를 놓으면 공통 대기 시간 "+PauseResumeDelayMs+"ms 후에 이 지연을 적용합니다.");
            }
            g=new Frame(editor,"연속 키  (화면 인식 일시정지와 잠시 멈춤 키의 영향 없음)",130,335,516,179);
            Header(g,"실행 키",11,72);Header(g,"동작 타입",91,97);Header(g,"입력 순서  ·  뗀 후 대기",196,212);
            for(int i=0;i<steps.Length;i++)
            {
                int index=i,y=50+i*30;
                steps[i]=new List<SequenceStep>();
                triggers[i]=KeyInput(g,"연속 "+(i+1)+" 실행 키",13,y,72);
                modes[i]=new Choice(g,"연속 "+(i+1)+" 동작 타입",93,y,97,"반복","해제");
                modes[i].SelectedIndexChanged+=Changed;
                previews[i]=ActionButton(g,"",198,y,210,25,delegate { EditSequence(index); });
                previews[i].TextAlign=ContentAlignment.MiddleLeft;
                previews[i].AutoEllipsis=true;
                previews[i].UseMnemonic=false;
                previews[i].AccessibleName="연속 "+(i+1)+" 순서";
                ActionButton(g,"편집",415,y,48,25,delegate { EditSequence(index); });
                var clear=ActionButton(g,"×",469,y,33,25,delegate { ClearSequence(index); });
                clear.AccessibleName="연속 "+(i+1)+" 지우기";
                tip.SetToolTip(clear,"이 연속 키의 실행 키와 모든 단계를 지웁니다.");
            }
            g=new Frame(editor,"랜덤 모드",130,520,88,100);
            random=new OptionCheck{Text="활성화",Bounds=Box(11,40,73,30)};
            g.Controls.Add(random);
            tip.SetToolTip(random,"반복 간격에 랜덤 시간을 더하거나 뺍니다. 반복 500ms, 랜덤 50ms이면 450~550ms입니다.");
            random.CheckedChanged+=Changed;
            g=new Frame(editor,"스타일",226,520,100,100);
            style=new Choice(g,"스타일",8,42,84,"시스템","라이트","다크");
            tip.SetToolTip(style,"시스템을 선택하면 Windows의 앱 색 설정을 따릅니다.");
            g=new Frame(editor,"대상 프로그램",334,520,127,100);
            window=new Choice(g,"동작할 프로그램명",8,24,111,"디아블로 IV","Diablo IV");
            window.SelectedIndexChanged+=Changed;
            game=ActionButton(g,"게임 창 지정",8,58,111,30,ConnectGame);
            g=new Frame(editor,"게임 창 최소화",469,520,177,100);
            parkMode=new Choice(g,"최소화 방식",8,24,161,"화면 밖 이동","실제 최소화");
            parkStatus=Caption(g,"",8,24,161,25,Accent,13,true);
            parkStatus.Visible=false;
            tip.SetToolTip(parkStatus,"전체 화면과 최대화 창에서는 게임을 벗어나면 입력이 일시정지됩니다. 게임 창 숨기기는 일반 창에서 사용할 수 있습니다.");
            autoPark=new OptionCheck{Text="자동 최소화",Bounds=Box(8,58,99,30)};
            g.Controls.Add(autoPark);
            parkToggle=ActionButton(g,"최소화",108,58,61,30,ToggleParking);
            tip.SetToolTip(parkMode,"일반 창은 화면 밖 이동과 실제 최소화 모두 입력을 계속 보냅니다. 실제 최소화 중에는 새 조준 좌표를 전달할 수 없습니다.");
            tip.SetToolTip(autoPark,"일반 창에서 실행 중 다른 창으로 전환하면 게임 창을 자동으로 숨깁니다.");
            tip.SetToolTip(parkToggle,"게임 창을 최소화하거나 원래 위치로 돌립니다. 수동 복구하면 다음 창 전환까지 유지됩니다.");
            fresh=ActionButton(this,"새파일",14,633,61,39,delegate { FileCommand("new"); });
            load=ActionButton(this,"열기",79,633,46,39,delegate { FileCommand("open"); });
            recent=ActionButton(this,"최근 파일",129,633,77,39,delegate { ShowRecentFiles(); });
            save=ActionButton(this,"저장",210,633,46,39,delegate { FileCommand("save"); });
            saveAs=ActionButton(this,"다른 이름",260,633,78,39,delegate { FileCommand("as"); });
            saveAs.AccessibleName="다른 이름으로 저장";
            demo=ActionButton(this,"테스트",342,633,60,39,ShowReceiver);
            hudButton=ActionButton(this,"화면 인식",406,633,80,39,delegate{EditHudSettings();});
            hudButton.AccessibleName="화면 인식 설정";
            tip.SetToolTip(demo,"테스트 창을 열거나 닫습니다. 닫으면 이전 게임 창을 다시 확인합니다.");
            run=ActionButton(this,"반복 시작",490,633,98,39,delegate { if(Active || Returning)Stop("중지했습니다.","중지 버튼");else StartRun(Keys.None,clock.ElapsedMilliseconds); });
            ActionButton(this,"닫기",592,633,54,39,delegate {Close();});
            tip.SetToolTip(fresh,"Ctrl+N");tip.SetToolTip(load,"Ctrl+O");tip.SetToolTip(save,"Ctrl+S");
            tip.SetToolTip(recent,"최근 파일 열기  Ctrl+Shift+O");
            tip.SetToolTip(saveAs,"다른 이름으로 저장  Ctrl+Shift+S");
            tip.SetToolTip(run,"화면 인식은 게임이 활성 상태일 때만 적용됩니다. 비활성 일반 창에는 화면 확인 없이 입력합니다.\n백그라운드 클릭에는 게임 안에서 시작 키로 좌표를 지정하세요.\n전체 화면과 최대화 창에서는 게임이 활성화될 때 입력을 시작합니다.");
            state=Caption(this,"",15,679,92,23,Accent,13,true);
            meter=Caption(this,"",107,679,449,23,Muted,13);
            modified=Caption(this,"",558,679,88,23,Amber,12);
            modified.TextAlign=ContentAlignment.MiddleRight;
            folder=AppDomain.CurrentDomain.BaseDirectory;
            Display(Profile.Empty(),null);
            SetNote("키 칸을 왼쪽 클릭한 뒤 키나 마우스 버튼을 누르세요. 지울 때는 ×를 누르세요.",false);
            if(statePath!=null)RestoreSession();
            SetStylePreference((AppStyle)style.SelectedIndex,SystemDark);
            style.SelectedIndexChanged+=delegate{
                SetStylePreference((AppStyle)style.SelectedIndex,SystemDark);
                activity.Write("스타일",style.Text);
            };
            autoPark.CheckedChanged+=AutoParkingChanged;
            parkMode.SelectedIndexChanged+=delegate{
                activity.Write("최소화 방식",parkMode.Text);
                if(parkingError!=null){parkingError=null;keepVisible=false;UpdateMeter();}
            };
            if(statePath!=null)parking.EnableRecovery(statePath,RecoveryEvent);
            if(gameFinder!=null)SelectGame(gameFinder,true);
            nextLookup=clock.ElapsedMilliseconds+LookupInterval;
            timer.Interval=15;
            timer.Tick+=Pulse;
            timer.Start();
            FormClosing+=ClosingForm;
            Microsoft.Win32.SystemEvents.SessionSwitch+=SessionChanged;
            ResumeLayout(true);
        }
        void RestoreSession()
        {
            WindowSession previous;
            try { previous=WindowSession.Read(statePath); }
            catch(Exception e) {
                activity.Write("오류","상태 복원 실패 · "+e.Message);
                SetNote("창 정보를 읽을 수 없어 새 파일로 시작했습니다.",true);
                return;
            }
            if(previous!=null){
                Rectangle area=Screen.FromRectangle(new Rectangle(previous.Position,Size)).WorkingArea;
                FitScreen(DesignWidth,DesignHeight,area);
                StartPosition=FormStartPosition.Manual;
                Location=WindowSession.Fit(previous.Position,Size,area);
                autoPark.Checked=previous.AutoPark;
                parkMode.SelectedIndex=previous.NativeMinimize ? 1 : 0;
                style.SelectedIndex=(int)previous.Style;
                returnKey=previous.ReturnKey;
                hudSettings=previous.Hud;
                lastIni=previous.LastIni;
                if(previous.RecentFiles!=null)recentFiles.AddRange(previous.RecentFiles);
            }
            // Only try the packaged example when no saved profile was selected.
            // A missing personal INI must never silently switch the user's keys.
            bool example=lastIni==null;
            string file=lastIni ?? WindowSession.Example(statePath);
            if(example && !File.Exists(file))return;
            string action=example ? "예제 열기" : "설정 복원";
            try{
                var loaded=Profile.Read(file);
                Display(loaded,file,previous==null || previous.RecentFiles==null);
                LogProfile(action,file,loaded);
            }
            catch(Exception e){
                activity.Write("오류",action+" 실패 · "+Path.GetFileName(file)+" · "+e.Message);
                Display(Profile.Empty(),null);
                SetNote((example ? "예제" : "마지막")+" 설정 파일을 열 수 없어 새 파일로 시작했습니다.  "+Path.GetFileName(file),true);
            }
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if(statePath!=null){
                var bounds=WindowState==FormWindowState.Normal ? Bounds : RestoreBounds;
                try {
                    new WindowSession{Position=bounds.Location,LastIni=lastIni,RecentFiles=recentFiles,AutoPark=autoPark.Checked,
                        NativeMinimize=parkMode.SelectedIndex==1,Style=(AppStyle)style.SelectedIndex,ReturnKey=returnKey,
                        Hud=hudSettings}.Save(statePath);
                }catch(Exception error){
                    activity.Write("오류","상태 저장 실패 · "+error.Message);
                    if(e.CloseReason==CloseReason.UserClosing)
                        MessageBox.Show("창 위치와 마지막 설정 경로, 스타일을 저장하지 못했습니다.\n"+error.Message,
                            "KeyWindow",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            }
            activity.Write("앱 종료",e.CloseReason.ToString());
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing){
                Microsoft.Win32.SystemEvents.SessionSwitch-=SessionChanged;
                CloseOsd();
                CancelUpdateCheck();
                CancelReturnCheck();
                CloseUpdateResult();
                if(Returning)FinishReturn("헬퍼 종료",false);
                DisposeTray();
                timer.Dispose();tip.Dispose();recentMenu.Dispose();
                if(Active || aim!=null || parking.Parked)FinishRun();
                if(receiver!=null && !receiver.IsDisposed){
                    receiver.FormClosing-=TestClosing;
                    receiver.Dispose();
                }
                try{ClearGameTab();}catch(COMException){ }
                ReleaseTaskbar();
                if(runningIcon!=null){runningIcon.Dispose();runningIcon=null;}
                if(pausedIcon!=null){pausedIcon.Dispose();pausedIcon=null;}
            }
            base.Dispose(disposing);
        }
        void SessionChanged(object sender,Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if(IsDisposed || !IsHandleCreated)return;
            if(InvokeRequired){BeginInvoke(new Action(delegate{SessionChanged(sender,e);}));return;}
            activity.Write("세션 변경",e.Reason.ToString());
            if(e.Reason==Microsoft.Win32.SessionSwitchReason.SessionLock)osdLocked=true;
            if(e.Reason==Microsoft.Win32.SessionSwitchReason.SessionUnlock)osdLocked=false;
            CloseOsd();
            CancelReturnCheck();
            ClearSchedule("Windows 세션 변경 · 예약 취소");
            bool interrupted=Active && target!=null && !target.Demo;
            Stop("Windows 세션 변경으로 중지했습니다.");
            if(interrupted)NotifyProblem("입력 중지","Windows 세션이 변경되었습니다.");
        }
        void Header(Control p,string text,int x,int w){Caption(p,text,x,22,w,26,Ink,13);}
        // Sequence triggers and steps conflict only with start/stop keys, in either assignment order.
        string KeyConflict(Keys key,KeyField current)
        {
            var fields=new[]{start}.Concat(extraStarts).Concat(stops);
            bool startOrStop=fields.Contains(current);
            if(!triggers.Contains(current))fields=fields.Concat(pauses).Concat(rules.Select(r=>r.Key));
            if(startOrStop)fields=fields.Concat(triggers);
            foreach(var f in fields)
                if(f!=current && Profile.Overlaps(f.Value,key))return f.AccessibleName;
            if(startOrStop)
                for(int i=0;i<steps.Length;i++)
                    if(steps[i].Any(s=>Profile.Overlaps(s.Key,key)))return "연속 키 "+(i+1)+" 단계";
            return null;
        }
        void HelpKey(KeyField k)
        {
            k.AttachHelp(tip);
            k.AcceptKey=delegate(Keys key){
                string other=KeyConflict(key,k);
                if(other==null)return true;
                SetNote("키 중복  ·  "+KeyName(key)+" 키는 ‘"+other+"’에서 이미 사용 중입니다.",true);
                return false;
            };
        }
        KeyField KeyInput(Control parent,string name,int x,int y,int width,int height=25)
        {
            var field=new KeyField(parent,name,x,y,width,height);
            field.Edited+=Changed;
            HelpKey(field);
            return field;
        }
        void RefreshPreview(int i)
        {
            var b=previews[i];
            bool empty=steps[i].Count==0;
            string text=empty ? "순서 지정" : SequenceDialog.Preview(steps[i]);
            b.Text=" "+text;
            b.SetColors(Edge,empty || modes[i].SelectedIndex==1 ? Subdued : Ink);
            tip.SetToolTip(b,empty ? "클릭하여 입력할 키와 대기 시간을 추가합니다." : text);
        }
        void EditSequence(int i)
        {
            if(Active)return;
            busy=true;
            try{
                using(var d=new SequenceDialog(i+1,triggers[i].Value,steps[i],key=>KeyConflict(key,triggers[i]))){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    ApplySequence(i,d.Result);
                }
            }finally{busy=false;ResetSample();}
        }
        void ClearSequence(int i)
        {
            if(Active)return;
            if(steps[i].Count>0 && MessageBox.Show(this,"연속 키 "+(i+1)+"의 실행 키와 순서를 모두 지울까요?","연속 키 지우기",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            ApplySequence(i,null);
        }
        void ApplySequence(int i,KeySequence sequence)
        {
            // Validate only the complete edit, after all fields have been updated.
            painting=true;
            try{
                steps[i]=sequence==null ? new List<SequenceStep>() : sequence.Steps;
                if(sequence==null)modes[i].SelectedIndex=0;
                triggers[i].Value=sequence==null ? Keys.None : sequence.Trigger;
            }finally{painting=false;}
            Changed(null,EventArgs.Empty);
        }
        void RememberSettings()
        {
            // Compare the values that would be saved, independent of the original INI format.
            savedSettings=profile.Serialize();
            valid=true;invalid=null;dirty=false;
        }
        static bool MatchesGame(Target game,string title)
        {
            return game!=null && game.IsGame && !game.Demo && game.Name==title && game.Valid;
        }
        internal void Display(Profile p,string file,bool remember=true)
        {
            if(Active)throw new InvalidOperationException("실행을 중지한 뒤 설정을 변경하세요.");
            if(p.Window!="디아블로 IV" && p.Window!="Diablo IV")throw new InvalidDataException("디아블로 IV 또는 Diablo IV용 프로필을 선택하세요.");
            p.Validate();
            if(target!=null && target.Demo)EndTestSession();
            bool retain=file!=null && MatchesGame(target,p.Window);
            if(retain){
                // Keep the exact window and its manual parking state, never the old
                // run or sampled hotkeys. A held key must be released before starting.
                engine=null;
                aim=null;
                ResetSample();
                activity.Write("창 지정 유지","프로필 변경 · "+TargetInfo());
            }else ResetBinding("프로필 변경");
            painting=true;
            try{
                profile=p;path=file;
                if(file!=null){
                    lastIni=Path.GetFullPath(file);
                    folder=Path.GetDirectoryName(lastIni);
                }
                Text=file!=null ? Path.GetFileNameWithoutExtension(file) : p.Name;
                start.Value=p.Start;
                for(int i=0;i<extraStarts.Length;i++)extraStarts[i].Value=p.ExtraStarts.ElementAtOrDefault(i);
                for(int i=0;i<stops.Length;i++)stops[i].Value=p.Stops.ElementAtOrDefault(i);
                for(int i=0;i<pauses.Length;i++)pauses[i].Value=p.Pauses.ElementAtOrDefault(i);
                var all=p.RuleRows();
                for(int i=0;i<rules.Length;i++){
                    var rule=all[i];
                    rules[i].Load(rule,rule!=null && p.DisabledRules.Contains(rule));
                    rules[i].SetAvailability(p.RandomEnabled);
                }
                var sequences=p.SequenceRows();
                for(int i=0;i<steps.Length;i++){
                    var s=sequences[i];
                    triggers[i].Value=s==null ? Keys.None : s.Trigger;
                    steps[i]=s==null ? new List<SequenceStep>() : new List<SequenceStep>(s.Steps);
                    modes[i].SelectedIndex=s==null || s.Type==0 ? 0 : 1;
                    RefreshPreview(i);
                }
                window.SelectedItem=p.Window;
                random.Checked=p.RandomEnabled;
                RememberSettings();
            }finally{painting=false;}
            if(remember && file!=null)RememberFile(lastIni);
            if(p.ConvertedSequenceHold)
                SetNote("이전 연속 키의 ‘누르고있기’를 ‘해제’로 불러왔습니다. 입력 순서와 대기 시간은 유지했습니다.",false);
            else if(retain)SetNote("게임 창 지정을 유지했습니다. 게임에서 시작 키 또는 연속 실행 키를 누르세요.",false);
            else SetNote("게임 창을 지정한 뒤 시작 키 또는 연속 실행 키를 누르세요. ‘테스트’에서 먼저 확인할 수 있습니다.",false);
            UpdateView();
        }
        internal Profile ReadEditor()
        {
            var starts=new[]{start}.Concat(extraStarts).Select(k=>k.Value).Where(k=>k!=Keys.None).ToArray();
            var p=new Profile{Name=Text,Start=starts.FirstOrDefault(),Window=window.Text,RandomEnabled=random.Checked,
                MinPress=profile.MinPress,MaxPress=profile.MaxPress};
            p.ExtraStarts.AddRange(starts.Skip(1));
            p.Stops.AddRange(stops.Select(k=>k.Value).Where(k=>k!=Keys.None));
            p.Pauses.AddRange(pauses.Select(k=>k.Value).Where(k=>k!=Keys.None));
            for(int i=0;i<rules.Length;i++)rules[i].Read(p,i+1);
            for(int i=0;i<steps.Length;i++){
                if(triggers[i].Value==Keys.None && steps[i].Count==0)continue;
                if(triggers[i].Value==Keys.None || steps[i].Count==0)
                    throw new InvalidDataException("연속 키 "+(i+1)+"의 실행 키와 동작 순서를 모두 지정하거나 오른쪽 ×로 행을 지우세요.");
                p.Sequences.Add(new KeySequence{Slot=i+1,Trigger=triggers[i].Value,Type=modes[i].SelectedIndex==0 ? 0 : 2,
                    Steps=new List<SequenceStep>(steps[i])});
            }
            p.Validate();
            return p;
        }
        void Changed(object sender,EventArgs args)
        {
            if(painting || Active)return;
            if(sender==window){
                if(target!=null && !target.Demo)ResetBinding("대상 프로그램 변경");
                if(!MatchesGame(savedGame,window.Text))savedGame=null;
            }
            if(engine!=null)engine=null;
            ResetSample();
            foreach(var row in rules)row.SetAvailability(random.Checked);
            for(int i=0;i<steps.Length;i++)RefreshPreview(i);
            try{
                profile=ReadEditor();
                if(!valid)activity.Write("설정 확인","입력 오류 해소");
                valid=true;invalid=null;
                SetNote("설정을 적용했습니다. 종료 키는 지정한 게임 창이나 테스트 창이 활성 상태일 때만 작동합니다.",false);
            }catch(InvalidDataException e){
                if(valid || invalid!=e.Message)activity.Write("설정 확인",e.Message);
                valid=false;invalid=e.Message;
                SetNote(invalid,true);
            }
            bool changed=!valid || profile.Serialize()!=savedSettings;
            if(dirty!=changed){
                dirty=changed;
                if(dirty)activity.Write("설정 변경","현재 프로필 편집");
                else activity.Write("설정 되돌림","편집 전 설정과 일치");
            }
            UpdateView();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(!busy && keyData==(Keys.Control|Keys.D)){OpenDiagnostics();return true;}
            if(!busy && !Active && !Returning){
                if(keyData==(Keys.Control|Keys.N)){FileCommand("new");return true;}
                if(keyData==(Keys.Control|Keys.O)){FileCommand("open");return true;}
                if(keyData==(Keys.Control|Keys.Shift|Keys.O)){ShowRecentFiles();return true;}
                if(keyData==(Keys.Control|Keys.S)){FileCommand("save");return true;}
                if(keyData==(Keys.Control|Keys.Shift|Keys.S)){FileCommand("as");return true;}
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void RememberFile(string file)
        {
            recentFiles.RemoveAll(p=>string.Equals(p,file,StringComparison.OrdinalIgnoreCase));
            recentFiles.Insert(0,file);
            if(recentFiles.Count>WindowSession.RecentLimit)recentFiles.RemoveAt(recentFiles.Count-1);
        }
        void BuildRecentMenu()
        {
            FillRecentMenu(recentMenu);
        }
        void FillRecentMenu(ToolStripDropDown recentMenu)
        {
            for(int i=recentMenu.Items.Count-1;i>=0;i--)recentMenu.Items[i].Dispose();
            recentMenu.Items.Clear();
            recentMenu.Font=Font;
            recentMenu.BackColor=Block.Value;
            recentMenu.ForeColor=Ink.Value;
            foreach(string file in recentFiles){
                string name=Path.GetFileName(file);
                string text=name.Length>42 ? name.Substring(0,22)+"…"+name.Substring(name.Length-19) : name;
                if(recentFiles.Any(p=>p!=file && string.Equals(name,Path.GetFileName(p),StringComparison.OrdinalIgnoreCase))){
                    string root=statePath ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"KeyWindow.state");
                    string dir=Path.GetDirectoryName(WindowSession.StoredIni(root,file));
                    if(string.IsNullOrEmpty(dir))dir=".";
                    text+="   ·   "+(dir.Length>34 ? "…"+dir.Substring(dir.Length-33) : dir);
                }
                var entry=new ToolStripMenuItem(text.Replace("&","&&")){ToolTipText=file,Tag=file};
                entry.Click+=delegate{ FileCommand("recent",file); };
                recentMenu.Items.Add(entry);
            }
            if(recentFiles.Count==0){
                recentMenu.Items.Add("최근 파일이 없습니다.").Enabled=false;
                return;
            }
            recentMenu.Items.Add(new ToolStripSeparator());
            recentMenu.Items.Add("최근 목록 지우기",null,delegate{
                if(Active || busy)return;
                recentFiles.Clear();
                activity.Write("최근 파일","목록 지우기");
                SetNote("최근 목록을 지웠습니다. INI 파일과 마지막 설정은 유지됩니다.",false);
            });
        }
        void ShowRecentFiles()
        {
            if(Active || busy)return;
            BuildRecentMenu();
            recentMenu.Show(recent,Point.Empty,ToolStripDropDownDirection.AboveRight);
        }
        void LogProfile(string action,string file,Profile loaded)
        {
            string name=Path.GetFileName(file);
            activity.Write(action,name+" · "+loaded.FormatName+" · "+loaded.SourceEncoding);
            if(!string.IsNullOrEmpty(loaded.ImportWarning))
                activity.Write("설정 경고",name+" · "+loaded.ImportWarning);
        }
        void FileCommand(string cmd,string file=null)
        {
            if(Active || busy || Returning)return;
            busy=true;
            try{
                if(cmd=="save" || cmd=="as"){SaveFile(cmd=="as");return;}
                if(!DiscardOrSave())return;
                if(cmd=="new"){Display(Profile.Empty(),null);activity.Write("새 설정","빈 프로필 생성");return;}
                if(file==null){
                    using(var d=new OpenFileDialog{Filter="KeyWindow 및 INPUT 설정 (*.ini)|*.ini",Title="설정 열기",RestoreDirectory=true,InitialDirectory=folder}){
                        if(d.ShowDialog(this)!=DialogResult.OK)return;
                        file=d.FileName;
                    }
                }
                var next=Profile.Read(file);
                Display(next,file);
                LogProfile(cmd=="recent" ? "최근 파일 열기" : "설정 열기",file,next);
            }catch(Exception e){
                activity.Write("오류","설정 열기 실패 · "+e.Message);
                if(cmd=="recent" && (e is FileNotFoundException || e is DirectoryNotFoundException)){
                    recentFiles.Remove(file);
                    SetNote("파일을 찾을 수 없어 최근 목록에서 제외했습니다.  "+Path.GetFileName(file),true);
                }else SetNote(e.Message,true);
            }
            finally{busy=false;ResetSample();UpdateView();}
        }
        internal void WriteFile(string file)
        {
            var copy=ReadEditor();
            string backup=copy.Save(file);
            if(backup!=null)activity.Write("설정 백업",Path.GetFileName(backup));
            LogProfile("설정 저장",file,copy);
            path=Path.GetFullPath(file);
            lastIni=path;
            RememberFile(path);
            folder=Path.GetDirectoryName(path);
            profile=copy;
            Text=Path.GetFileNameWithoutExtension(path);
            RememberSettings();
            SetNote(Path.GetFileName(path)+" 저장 완료"+(backup==null ? "" : " · 원본 백업 "+Path.GetFileName(backup)),false);
            UpdateView();
        }
        bool SaveFile(bool choose)
        {
            string file=path;
            try{
                if(choose || file==null){
                    using(var d=new SaveFileDialog{DefaultExt="ini",AddExtension=true,Filter="KeyWindow 설정 (*.ini)|*.ini",
                        Title="설정 저장",OverwritePrompt=true,InitialDirectory=folder,
                        FileName=Text+".ini",RestoreDirectory=true}){
                        if(d.ShowDialog(this)!=DialogResult.OK)return false;
                        file=d.FileName;
                    }
                }
                WriteFile(file);
                return true;
            }catch(Exception e){
                activity.Write("오류","설정 저장 실패 · "+Path.GetFileName(file)+" · "+e.Message);
                SetNote(e.Message,true);
                MessageBox.Show(this,e.Message,"저장하지 못했습니다",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return false;
            }
        }
        bool DiscardOrSave()
        {
            if(!dirty)return true;
            var answer=MessageBox.Show(this,"‘"+Text+"’의 변경 사항을 저장할까요?","설정 저장",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
            return answer==DialogResult.No || (answer==DialogResult.Yes && SaveFile(false));
        }
        void ClosingForm(object sender,FormClosingEventArgs e)
        {
            timer.Stop();busy=true;
            CloseOsd();
            Stop("중지했습니다.","헬퍼 종료 요청");
            if(e.CloseReason==CloseReason.UserClosing && !DiscardOrSave()){
                activity.Write("종료 취소","설정 편집으로 복귀");
                e.Cancel=true;busy=false;ResetSample();timer.Start();
            }else ClearSchedule("헬퍼 종료 · 예약 취소");
        }
        void ResetSample(){sampled=false;pressed.Clear();ignoredButtons.Clear();ResetPauseKeys();}
        string TargetInfo()
        {
            return target==null ? "대상 미지정" :
                target.Name+" PID="+target.Pid+" HWND=0x"+target.Window.ToInt64().ToString("X");
        }
        void ResetBinding(string reason)
        {
            UnbindSchedule(reason);
            CloseOsd();
            CancelReturnCheck();
            RestoreGame("창 지정 해제");
            parkingError=null;
            keepVisible=false;
            if(target!=null)activity.Write("창 지정 해제",reason+" · "+TargetInfo());
            aim=null;target=null;engine=null;ResetSample();
            savedGame=null;
            if(receiver!=null && !receiver.IsDisposed){
                receiver.FormClosing-=TestClosing;
                receiver.Close();
            }
            receiver=null;
        }
        void TestClosing(object sender,FormClosingEventArgs e)
        {
            if(e.Cancel || sender!=receiver || Disposing || IsDisposed)return;
            // Release held keys while the private receiver still owns its handle.
            if(Active)Stop("테스트를 중지했습니다.","테스트 창 닫기");
            receiver=null;
            EndTestSession();
            UpdateView();
        }
        void EndTestSession()
        {
            if(target==null || !target.Demo)return;
            if(Active)Stop("테스트를 중지했습니다.","테스트 종료");
            // A failed release to an already destroyed receiver may have restored
            // the binding through Fail while Stop was on the stack.
            if(target==null || !target.Demo)return;
            var previous=savedGame;
            ResetBinding("테스트 종료");
            if(MatchesGame(previous,window.Text)){
                target=previous;
                activity.Write("창 지정 복원","테스트 종료 · "+TargetInfo());
                SetNote("이전 게임 창을 다시 지정했습니다. 게임에서 시작 키를 누르세요.",false);
            }else{
                SetNote("테스트를 종료했습니다. 게임 창을 지정하세요.",false);
                if(previous!=null && !previous.StillOwned)NotifyProblem("게임 창 종료","테스트 중에 지정한 게임 창이 닫혔습니다.");
            }
        }
        void ShowReceiver(object sender,EventArgs args)
        {
            if(Active)return;
            if(receiver!=null && !receiver.IsDisposed){receiver.Close();return;}
            var previous=MatchesGame(target,window.Text) ? target : null;
            try{
                if(previous!=null){
                    UnbindSchedule("테스트 창 선택");
                    RestoreGame("테스트 창 선택");
                    parkingError=null;
                    keepVisible=false;
                    aim=null;target=null;engine=null;ResetSample();
                    activity.Write("창 지정 유지","테스트 중 게임 입력 중단 · "+previous.Name);
                }else ResetBinding("테스트 창 선택");
                savedGame=previous;
                receiver=new ReceiverForm{StartPosition=FormStartPosition.Manual};
                Rectangle area=Screen.FromControl(this).WorkingArea;
                int x=Right+8;
                if(x+receiver.Width>area.Right)x=Math.Max(area.Left,Left-receiver.Width-8);
                receiver.Location=new Point(x,Math.Max(area.Top,Math.Min(Top,area.Bottom-receiver.Height)));
                // Keep this receiver selectable even while the helper is minimized.
                receiver.Show();
                target=Target.ForTest(receiver.Handle);
                receiver.FormClosing+=TestClosing;
                activity.Write("창 지정","테스트 창 열기 · "+TargetInfo());
                SetNote("테스트 창을 클릭하고 시작 키 또는 연속 실행 키를 눌러 보세요. 입력은 테스트 창으로만 보냅니다.",false);
            }catch(Exception e){
                activity.Write("오류","테스트 창 열기 실패 · "+e.Message);
                if(receiver!=null)ResetBinding("테스트 창 오류");
                savedGame=null;
                if(MatchesGame(previous,window.Text))target=previous;
                SetNote(e.Message,true);
            }
            UpdateView();
        }
        void ConnectGame(object sender,EventArgs args)
        {
            if(!Active && target!=null && target.Demo && MatchesGame(savedGame,window.Text)){
                EndTestSession();
                UpdateView();
                return;
            }
            SelectGame(Target.FindGame,false);
        }
        void SelectGame(Func<string,Target> finder,bool startup)
        {
            if(Active)return;
            bool keepNotice=startup && (noticeError || profile.ConvertedSequenceHold);
            string source=startup ? "자동" : "수동";
            ResetBinding("게임 창 재지정");
            lookupProblem=null;
            try{
                target=finder(startup ? profile.Window : window.Text);
                activity.Write("창 지정",source+" · "+TargetInfo());
                if(!keepNotice){
                    if(target==null)SetNote("게임 창을 기다리고 있습니다. 연결되면 게임에서 시작 키를 누르세요.",false);
                    else if(!target.Demo && OriginalRunning())SetNote("기존 INPUT을 종료한 뒤 시작하세요.",true);
                    else if(profile.Rules.Count==0 && profile.Sequences.Count==0)SetNote("동작 키나 연속 키를 지정하거나 설정 파일을 여세요.",false);
                    else SetNote((startup ? "게임 창 자동 지정 완료  ·  " : "")+"게임에서 시작 키를 누르세요.  "+
                        string.Join(" / ",profile.StartKeys.Select(KeyName))+"  ·  일반 창에서는 조준할 곳에 커서를 두세요.",false);
                }
            }catch(Exception e){
                lookupProblem=e.Message;
                activity.Write("오류",source+" 창 지정 실패 · "+e.Message);
                ResetBinding("게임 창 지정 실패");
                if(!keepNotice)SetNote(e.Message,true);
            }
            UpdateView();
        }
        void RecoveryEvent(string action,string detail)
        {
            activity.Write(action,detail);
            if(action=="비정상 종료 복구")RecordRecovery(detail);
            else if(action=="비정상 종료 복구 실패"){
                RecordRecovery("복구 실패 · "+detail);
                NotifyProblem("게임 창 복구 실패",detail);
            }
        }
        // Keep detection separate from input. A newly found game always starts idle,
        // even if F1 or a sequence key was held while the old window closed.
        internal void CheckGameConnection(long now)
        {
            if(busy || Returning || Active || receiver!=null || now<nextLookup)return;
            nextLookup=now+LookupInterval;
            if(parking.RecoveryPending)parking.RecoverPending();
            if(gameFinder==null || target!=null || parking.Parked || !valid)return;
            Target candidate;
            try{
                candidate=gameFinder(window.Text);
                if(candidate!=null && !MatchesGame(candidate,window.Text))return;
            }catch(Exception e){
                if(lookupProblem!=e.Message){
                    lookupProblem=e.Message;
                    activity.Write("자동 연결 대기",lookupProblem);
                    SetNote(lookupProblem,true);
                }
                return;
            }
            if(candidate==null){
                if(lookupProblem!=null){
                    lookupProblem=null;
                    SetNote("게임 창을 기다리고 있습니다.",false);
                }
                return;
            }
            lookupProblem=null;
            target=candidate;
            engine=null;
            aim=null;
            ResetSample();
            activity.Write("창 지정","자동 재연결 · "+TargetInfo());
            SetNote("게임 창에 다시 연결했습니다. 게임에서 시작 키를 누르세요.",false);
            UpdateView();
        }
        static bool OriginalRunning()
        {
            var others=Process.GetProcessesByName("INPUT");
            try
            {
                using (var self=Process.GetCurrentProcess())
                    return others.Any(p=>p.SessionId==self.SessionId && p.MainWindowHandle!=IntPtr.Zero);
            }
            finally { foreach (var p in others) p.Dispose(); }
        }
        bool CanStart()
        {
            if(busy || Returning || target==null)return false;
            if(!valid)return RejectStart(invalid);
            string issue=!target.Valid ? "창 연결 또는 제목 변경" : target.Hidden ? "창 숨김" :
                target.Minimized && !parking.Parked ? "실제 최소화" : target.Hung ? "응답 없음" : null;
            if(issue!=null)return RejectStart("대상 창 상태를 확인하고 다시 시작하세요. · "+issue);
            if(!target.Demo && OriginalRunning()){
                return RejectStart("기존 INPUT을 종료한 뒤 다시 시작하세요.");
            }
            return true;
        }
        bool RejectStart(string message)
        {
            activity.Write("시작 불가",message+" · "+TargetInfo());
            SetNote(message,true);
            return false;
        }
        string DisplayName
        {
            get { return runDisplay==GameDisplay.Maximized ? "최대화" :
                runDisplay==GameDisplay.FullScreen ? "전체 화면" : "일반 창"; }
        }
        Engine CreateEngine(GameDisplay display)
        {
            runDisplay=display;
            var bound=target;
            Func<bool> focus=null;
            if(display!=GameDisplay.Windowed)
                focus=()=>bound.Foreground && !bound.Minimized && !bound.Hidden;
            var created=new Engine(bound,profile,delegate(string detail,bool recovered){
                activity.Write("입력 복구",detail+" · "+TargetInfo());
                if(recovered)RecordRecovery(detail);
                else RecordInputError(detail);
            },focus){ReadAim=()=>aim,Area=new AimSession.GameArea(parking.SavedSize){Log=activity.Write},
                LogRecoveryWait=detail=>activity.Write("입력 복구",detail+" · "+TargetInfo())};
            ConfigureHud(created,bound);
            return created;
        }
        void ConfigureHud(Engine run,Target bound)
        {
            if(!bound.IsGame || bound.Demo || !hudSettings.Enabled){
                run.OpenHud=null;
                return;
            }
            run.OpenHud=delegate{
                ReleaseIdleHud();
                return OpenHud(bound.Window,bound.Pid);
            };
        }
        string RunInfo()
        {
            var size=engine.GameSize;
            return TargetInfo()+" · "+Text+" · "+(target.Demo ? "테스트" : DisplayName)+
                (engine.ForegroundOnly ? " · 직접 플레이" : "")+
                (size.IsEmpty ? "" : " · 게임 영역 "+size.Width+"×"+size.Height)+
                " · 자동 최소화 "+(engine.ForegroundOnly || target.Demo ? "미적용" : autoPark.Checked ? parkMode.Text : "끄기")+
                (aim==null ? (engine.UsesMouse && !engine.ForegroundOnly && !target.Demo ? " · 마우스 좌표 미지정" : "") : " · "+aim.Status);
        }
        bool RefreshDisplay(long now)
        {
            if(!Active || !target.IsGame || target.Demo || target.Minimized ||
                target.Hidden || target.Hung || !target.Valid || (aim!=null && aim.Moving))return false;
            var current=AimSession.DetectDisplay(target);
            if(parking.Parked && (current!=GameDisplay.Windowed || parking.WorkAreaChanged)){
                RestoreGame("화면 구성 변경");
                current=AimSession.DetectDisplay(target);
                keepVisible=true;
                UpdateView();
            }
            if(current==runDisplay)return false;
            string before=DisplayName;
            engine.ChangeDisplay(current!=GameDisplay.Windowed,now);
            runDisplay=current;
            if(aim!=null)aim.ResetAfterMinimize();
            var size=engine.Area.Current;
            activity.Write("화면 모드 변경",before+" → "+DisplayName+" · 게임 영역 "+size.Width+"×"+size.Height);
            return true;
        }
        internal bool RecaptureAim(Keys startKey,Func<Target,AimSession> capture)
        {
            if(!Active || engine.SequenceOnly || engine.ForegroundOnly || !target.IsGame || target.Demo ||
                target.Minimized || parking.Parked)return false;
            try{
                if(!AimSession.Recapture(target,ref aim,capture)){
                    activity.Write("조준 재지정 취소","일반 창 안에서 시작 키를 누르세요.");
                    return false;
                }
            }catch(InvalidOperationException e){
                activity.Write("조준 재지정 취소",e.Message);
                return false;
            }
            activity.Write("조준 재지정",KeyName(startKey)+" · "+aim.Status);
            return true;
        }
        AimSession CaptureAim(Target game)
        {
            var session=AimSession.Capture(game);
            if(session!=null)session.Log=activity.Write;
            return session;
        }
        bool StartRun(Keys startKey,long now)
        {
            if((Active && !engine.SequenceOnly) || !CanStart())return false;
            bool fromKey=startKey!=Keys.None;
            try{
                if(profile.Rules.Count==0)
                    return RejectStart("실행할 동작 키를 지정하세요. 연속 키는 해당 실행 키를 누르면 바로 시작합니다.");
                var display=Active ? runDisplay : AimSession.DetectDisplay(target);
                if(fromKey && target.IsGame && (!target.Foreground || target.Minimized))return false;
                bool capture=fromKey && target.IsGame && display==GameDisplay.Windowed;
                // A mouse sequence may already own an in-flight transfer. Keep
                // its original window position until that transfer is restored.
                if(capture && !AimSession.Recapture(target,ref aim,CaptureAim))
                    return RejectStart("일반 창 안에 커서를 두고 시작 키를 누르세요. 좌표 없이 실행하려면 ‘반복 시작’을 누르세요.");
                if(!capture)aim=null;
                bool starting=!Active;
                if(starting)engine=CreateEngine(display);
                engine.Start(now,aim!=null && aim.Waiting);
                if(starting)RunStarted(now);
                paused=InputPaused(false);
                activity.Write("시작",(fromKey ? KeyName(startKey) : "반복 시작 버튼")+" · "+RunInfo());
                if(engine.FocusPaused)activity.Write("일시정지","게임 활성화 대기");
                else if(engine.RegularBlock!=null)activity.Write(paused ? "일시정지" : "일반 동작 대기",engine.RegularBlock);
                UpdateView();
                return true;
            }catch(Exception e){Fail(e);UpdateView();return false;}
        }
        void RestoreGame(string reason,bool reveal=false)
        {
            if(!parking.Parked)return;
            string method=parking.Method;
            bool native=parking.Native;
            parking.Restore(Active ? engine.Area : null);
            if(aim!=null)aim.Restore();
            if(Active)engine.CheckGameSize();
            if(native && Active){
                if(aim!=null)aim.ResetAfterMinimize();
                engine.WindowRestored();
            }
            if(reveal && !AimSession.Parking.Reveal(target,Handle)){
                parkingError="게임 창을 앞으로 가져오지 못했습니다. 작업 표시줄에서 게임을 선택하세요.";
                RecordRecovery("복구 실패 · "+parkingError);
                activity.Write("오류",parkingError+" · "+TargetInfo());
                NotifyProblem("게임 창 복구 실패",parkingError);
                return;
            }
            if(target!=null && target.StillOwned)RecordRecovery("게임 창 · "+reason+" · "+method);
            activity.Write("게임 창 복구",reason+" · "+method+" · "+TargetInfo());
        }
        void ParkGame(bool automatic)
        {
            if(parking.Parked || (Active && engine.ForegroundOnly) || (aim!=null && !aim.Delivered))return;
            parkingError=null;
            try{
                parking.Minimize(target,parkMode.SelectedIndex==1,Active ? engine.Area : null);
                if(parking.Parked){
                    if(Active)engine.CheckGameSize();
                    keepVisible=false;
                    activity.Write("게임 창 최소화",(automatic ? "자동" : "수동")+" · "+parking.Method+" · "+TargetInfo());
                }
            }catch(Exception e){
                if(parking.Parked)throw;
                if(Active)engine.CheckGameSize();
                keepVisible=true;
                activity.Write("최소화 보류",(automatic ? "자동" : "수동")+" · "+parkMode.Text+" · "+e.Message+
                    (Active ? " · 입력 유지" : "")+" · "+TargetInfo());
                parkingError=e.Message;
            }
        }
        void ToggleParking(object sender,EventArgs args)
        {
            if(target==null || !target.StillOwned)return;
            try{
                // The taskbar may have changed the real state since the last timer tick.
                parkingError=null;
                if(target.Minimized)parking.ObserveMinimize(target);
                else if(parking.RestoredExternally)RestoreGame("Windows 직접");
                if(parking.Parked){
                    keepVisible=true;
                    RestoreGame("수동",true);
                }else ParkGame(false);
            }catch(Exception e){Fail(e);}
            UpdateView();
        }
        void AutoParkingChanged(object sender,EventArgs args)
        {
            parkingError=null;
            keepVisible=false;
            activity.Write("자동 최소화",autoPark.Checked ? "켜기" : "끄기");
            if(!autoPark.Checked){
                try{RestoreGame("자동 해제",true);}
                catch(Exception e){Fail(e);}
            }
            UpdateView();
        }
        void FinishRun()
        {
            var session=aim;
            aim=null;
            parkingError=null;
            keepVisible=false;
            Exception releaseError=null;
            try { if(Active)engine.Stop(); }
            catch(Exception e){releaseError=e;}
            RunEnded();
            try {
                RestoreGame("중지");
                if(session!=null)session.Restore();
            }
            catch(Exception e){
                if(releaseError==null)throw;
                throw new InvalidOperationException(releaseError.Message+" "+e.Message,releaseError);
            }
            if(releaseError!=null)throw releaseError;
        }
        bool Stop(string message,string reason=null)
        {
            if(Returning)FinishReturn("귀환 취소 요청"+(reason==null ? "" : " · "+reason),false);
            if (Active || aim!=null || parking.Parked)
            {
                try {
                    FinishRun();
                    RecordStop(reason ?? message);
                    activity.Write("중지",(reason ?? message)+" · "+TargetInfo());
                    SetNote(message,false);
                }
                catch (Exception e) { Fail(new InvalidOperationException((reason ?? message)+" · "+e.Message,e));UpdateView();return false; }
            }
            UpdateView();
            return true;
        }
        void Fail(Exception e)
        {
            ClearSchedule("입력 오류 · 예약 취소");
            bool notify=target!=null && !target.Demo;
            string reason=e.Message;
            if (Active || aim!=null || parking.Parked)
            {
                try { FinishRun(); }
                catch (Exception release) { reason+=" "+release.Message; }
            }
            // A notification timeout or a temporary title change does not change window ownership.
            // Stop the old run before a later idle lookup can attach a new game.
            RunEnded();
            bool keep=target!=null && target.StillOwned;
            RecordInputError(reason);
            RecordStop(reason);
            activity.Write("오류",e.GetType().Name+" · "+reason+" · "+TargetInfo());
            if(notify)NotifyProblem(!keep ? "게임 창 종료" : reason.Contains("복구") ? "게임 창 복구 실패" : "입력 중지",reason);
            if(keep){
                engine=null;
                paused=false;
                ResetSample();
            }else if(target!=null && target.Demo && savedGame!=null){
                EndTestSession();
                return;
            }else ResetBinding("대상 창 종료 또는 소유자 변경");
            activity.Write("중지",reason+(keep ? " · 창 지정 유지" : " · 대상 미지정"));
            SetNote("중지  ·  "+reason,true);
        }
        void StopForDeath()
        {
            ClearSchedule("캐릭터 사망 · 예약 취소");
            const string message="캐릭터 사망으로 중지했습니다.";
            if(Stop(message,"화면 인식 · 캐릭터 사망"))SetNote(message,false,true);
            NotifyProblem("캐릭터 사망","일반 동작과 연속 키를 중지했습니다.");
        }
        void SetNote(string s,bool error,bool showWhileIdle=false)
        {
            notice=s;
            noticeError=error;
            showNotice=showWhileIdle;
            UpdateMeter();
        }
        void UpdateMeter()
        {
            string mode=target==null ? "" : target.Minimized ? "실제 최소화" : parking.Parked ? parking.Method :
                (sampled ? previousForeground : target.Foreground) ? "활성" : "비활성";
            string label=target==null ? (gameFinder==null ? "‘게임 창 지정’ 또는 ‘테스트’를 선택하세요." : window.Text+" · 자동 연결 대기") : target.Name+" · "+mode;
            if(Returning)label+=" · 귀환 키 "+KeyName(returnKey);
            else if(CheckingReturn)label="예약 귀환 · 마을 화면 확인 중";
            else if(!Active && ReturnScheduled)label+=" · 예약 귀환 대기 ("+KeyName(returnKey)+")";
            if(target!=null && target.Demo && savedGame!=null)label+=" · 게임 창 지정 유지";
            if(Active && engine.ForegroundOnly)
                label+=" · "+DisplayName+(engine.FocusPaused ? " · 게임 복귀 대기" : " · 직접 플레이");
            if(Active && trayPaused)label+=" · 트레이에서 재개";
            else if(Active && ProtectingReturn)label+=" · 귀환 보호 중";
            else if(Active && engine.WaitingForWindow)label+=" · "+engine.WaitStatus;
            else if(Active && !engine.FocusPaused && engine.HudStatus!=null)label=engine.HudStatus+" · "+label;
            if(Active && !engine.ForegroundOnly && aim!=null)label+=" · "+aim.Status;
            if(Active && target.IsGame && !engine.ForegroundOnly && aim==null && engine.UsesMouse)
                label+=" · 백그라운드 클릭은 게임에서 시작 키로 좌표 지정";
            bool error=parkingError!=null || (!Active && noticeError);
            meter.SetTone(error ? Amber : Muted);
            string text=parkingError ?? (error || (!Active && showNotice) ? notice : label);
            if(!error && Active && !engine.ForegroundOnly && aim!=null && TextRenderer.MeasureText(text,meter.Font).Width>meter.Width){
                string phase=trayPaused ? "트레이에서 재개" : ProtectingReturn ? "귀환 보호 중" :
                    engine.WaitingForWindow ? engine.WaitStatus : engine.RegularBlock ?? mode;
                text=phase+" · "+aim.Status;
            }
            meter.Text=text;
            string hint=parkingError ?? (Active || string.IsNullOrEmpty(notice) ? label : notice);
            if(tip.GetToolTip(meter)!=hint)tip.SetToolTip(meter,hint);
        }
        bool InputPaused(bool pauseKey)
        {
            return trayPaused || ProtectingReturn || engine.FocusPaused || engine.WaitingForWindow ||
                (engine.SequenceCount==0 && (pauseKey || engine.RegularBlock!=null));
        }
        void UpdateView()
        {
            bool ready=target!=null,running=Active;
            if(!running){paused=false;RunEnded();}
            string stop=valid ? KeyName(profile.Stops[0]) : "";
            state.Text=Returning ? "귀환 요청" : running ? paused ? "일시정지" :
                engine.SequenceOnly || engine.RegularBlock!=null ? "연속 실행 중" : "실행 중" :
                !valid ? "설정 확인" : ready ? "준비" : "대상 미지정";
            state.SetTone(running ? Accent : !valid ? Amber : Muted);
            modified.Text=dirty ? "저장 안 됨" : "";
            modified.Visible=dirty;
            meter.Width=Px(dirty ? 449 : 539);
            if(!valid)SetNote(invalid,true);
            else UpdateMeter();
            foreach(Control group in editor.Controls)
                if(group!=autoPark.Parent && group!=style.Parent)group.Enabled=!running;
            editor.Enabled=!Returning;
            fresh.Enabled=load.Enabled=recent.Enabled=save.Enabled=saveAs.Enabled=demo.Enabled=!running && !Returning;
            hudButton.Enabled=!Returning && !CheckingReturn;
            if(hudEditor!=null)hudEditor.SetReturning(Returning || CheckingReturn || ProtectingReturn);
            tip.SetToolTip(hudButton,hudButton.Enabled ? "화면 인식 설정 · "+(hudSettings.Enabled ? "사용 중" : "꺼짐") :
                "예약 귀환이 끝난 뒤 설정할 수 있습니다.");
            if(running && recentMenu.Visible)recentMenu.Close();
            showingRestore=parking.Parked || (ready && target.Minimized);
            bool direct=running && engine.ForegroundOnly;
            autoPark.Enabled=!direct;
            parkMode.Enabled=!showingRestore && !direct;
            parkMode.Visible=parkMode.Enabled;
            parkStatus.Text=showingRestore ? (target.Minimized ? "실제 최소화 상태" : "화면 밖 이동 상태") :
                direct ? DisplayName+" · 직접 플레이" : "";
            parkStatus.Visible=showingRestore || direct;
            parkToggle.Text=showingRestore ? "복구" : "최소화";
            parkToggle.SetColors(showingRestore ? Primary : Edge,showingRestore ? OnColor : Ink);
            parkToggle.Enabled=showingRestore || (!direct && ready && target.IsGame && !target.Demo && (aim==null || aim.Delivered));
            run.Enabled=Returning || running || (ready && valid && (!target.Minimized || parking.Parked));
            run.Text=Returning ? "귀환 취소" : running ? "중지  ("+stop+")" : "반복 시작";
            run.SetColors(running ? StopFill : ready ? Primary : Edge,running || ready ? OnColor : Ink);
            UpdateTaskbar();
            UpdateTray();
            game.Text=savedGame!=null ? "게임으로 복귀" : "게임 창 지정";
            game.SetColors(ready && !target.Demo ? Connected : Edge,ready && !target.Demo ? OnColor : Ink);
            demo.SetColors(ready && target.Demo ? Connected : Edge,ready && target.Demo ? OnColor : Ink);
            if(!running && receiver!=null && !receiver.IsDisposed)receiver.ShowSequences(valid ? profile : null,null,0);
        }
        void Pulse(object sender,EventArgs args)
        {
            long now=clock.ElapsedMilliseconds;
            if(trayMenu!=null && trayMenu.Visible && now>=nextMenuRefresh)RefreshTrayMenu(now);
            if(Returning){TickReturn(now);TickOsd(now);return;}
            if(CheckingReturn)TickReturnCheck(now);
            if(target==null || parking.RecoveryPending)CheckGameConnection(now);
            if(busy || target==null){
                if(!Active)CheckScheduledStop(now);
            }else{
                SampleControls(target.Foreground,Held,now);
                if(taskbarRefreshAt!=0 && now>=taskbarRefreshAt)UpdateTaskbar(true);
            }
            TickOsd(now);
            if(updateQuery!=null || pendingUpdate!=null)PollUpdate(ContainsFocus,ShowUpdate);
        }
        internal void SampleControls(bool foreground,Func<Keys,bool> held,long now)
        {
            if(Returning){TickReturn(now);return;}
            if(busy || target==null)return;
            try{
                // Validate even after delivery, before a scheduled return, a new
                // capture, or a restore could replace the evidence of a resize.
                if(Active && (aim==null || !aim.Moving))engine.CheckGameSize();
                if(CheckScheduledStop(now))return;
                if(target.Demo && savedGame!=null && !savedGame.StillOwned){
                    savedGame=null;
                    activity.Write("창 지정 해제","테스트 중 게임 창 종료");
                    NotifyProblem("게임 창 종료","테스트 중에 이전 게임 창이 닫혔습니다.");
                    UpdateView();
                }
                if(target.Demo && !target.StillOwned){
                    EndTestSession();
                    UpdateView();
                    return;
                }
                // IsIconic can change before Windows finishes switching foreground windows.
                if(target.Minimized){
                    foreground=false;
                    if((Active || parking.Parked) && parking.ObserveMinimize(target)){
                        keepVisible=false;
                        parkingError=null;
                        activity.Write("게임 창 최소화","Windows 직접 · "+parking.Method+" · "+TargetInfo());
                        UpdateView();
                    }
                }else if(foreground || parking.RestoredExternally){
                    parkingError=null;
                    keepVisible=!foreground;
                    if(parking.Parked){RestoreGame(foreground ? "게임 활성화" : "Windows 직접");UpdateView();}
                }
                // Observe idle windows without taking ownership or restoring them on exit.
                if(!Active && !parking.Parked && showingRestore!=target.Minimized)UpdateView();
                if(!Active && now>=checkTargetAt){
                    checkTargetAt=now+120;
                    if(!target.StillOwned){
                        if(!target.Demo)NotifyProblem("게임 창 종료","지정한 게임 창이 닫혔거나 변경되었습니다.");
                        ResetBinding("대상 창 종료 또는 소유자 변경");
                        SetNote(gameFinder!=null ? "게임 종료 · 자동 연결 대기" : "대상 창이 닫혔거나 변경되었습니다. 창을 다시 지정하세요.",true);UpdateView();return;
                    }
                }
                if(!valid)return;
                bool sameContext=sampled && previousForeground==foreground;
                bool focusChanged=sampled && !sameContext;
                bool refresh=RefreshDisplay(now) || !sameContext;
                Keys startKey=Keys.None,stopKey=Keys.None;
                var down=new HashSet<Keys>();
                // On focus return, remember held keys without treating them as new presses.
                if(foreground){
                    foreach(var key in profile.StartKeys){
                        if(!held(key))continue;
                        down.Add(key);
                        if(sameContext && !pressed.Contains(key))startKey=key;
                    }
                    foreach(var key in profile.Stops){
                        // Older INPUT profiles can share the primary start and stop key.
                        if(key==profile.Start){
                            if(!Active || !down.Contains(key))continue;
                        }else{
                            if(!held(key))continue;
                            down.Add(key);
                        }
                        if(sameContext && !pressed.Contains(key) && stopKey==Keys.None)stopKey=key;
                    }
                    foreach(var s in profile.Sequences)
                        if(s.Type==0 && !down.Contains(s.Trigger) && held(s.Trigger))down.Add(s.Trigger);
                    if(returnKey!=Keys.None && !down.Contains(returnKey) && held(returnKey))down.Add(returnKey);
                }
                var last=new HashSet<Keys>(pressed);
                pressed.Clear();pressed.UnionWith(down);
                bool pause=SamplePauseKeys(foreground,held,now);
                previousForeground=foreground;sampled=true;
                // Focus can change between polling the window and reading the keyboard.
                if(stopKey!=Keys.None && (!target.IsGame || target.Foreground)){
                    if(Active)Stop(KeyName(stopKey)+" 키로 중지했습니다.");
                    else if(refresh)UpdateView();
                    return;
                }
                // Stop bindings take precedence. Only a fresh, physical key-down
                // in the target may start protection, never a focus change.
                bool wasProtecting=ProtectingReturn;
                if(Active && hudSettings.Enabled && !trayPaused && foreground && sameContext && down.Contains(returnKey) &&
                    !last.Contains(returnKey) && !IsStopBinding(returnKey) &&
                    (!target.IsGame || target.Foreground))ProtectManualReturn(now);
                if(Active)CheckManualReturn(now);
                refresh|=wasProtecting!=ProtectingReturn;
                bool wasRunning=Active;
                if(focusChanged && wasRunning){
                    activity.Write("창 전환",foreground ? "대상 활성" : "대상 비활성");
                    // Game -> another application never deactivates the helper.
                    // Refresh both buttons even when the run and target are unchanged.
                    QueueTaskbarRefresh();
                }
                bool waitingForWindow=Active && engine.WaitingForWindow;
                bool recovering=Active && engine.RecoveryPending;
                if(waitingForWindow || ProtectingReturn)startKey=Keys.None;
                if(startKey!=Keys.None && stopKey==Keys.None && !pause && !trayPaused && Active && !engine.SequenceOnly)refresh|=RecaptureAim(startKey,CaptureAim);
                if(startKey!=Keys.None && !pause && !trayPaused && (!Active || engine.SequenceOnly) && !StartRun(startKey,now))return;
                if(target==null)return;
                foreach(var seq in profile.Sequences){
                    if(trayPaused || ProtectingReturn || seq.Type!=0)continue;
                    if(!sameContext || last.Contains(seq.Trigger) || !down.Remove(seq.Trigger))continue;
                    bool idle=!Active;
                    bool enabled=idle || !engine.IsSequenceRunning(seq);
                    if(waitingForWindow && enabled)continue;
                    if(target.IsGame && !target.Foreground)break;
                    if(idle){
                        if(!CanStart())return;
                        engine=CreateEngine(AimSession.DetectDisplay(target));
                    }
                    // Check the point once before starting any row on this trigger.
                    // Otherwise a failed mouse capture would toggle only its keyboard rows.
                    var rows=profile.Sequences.Where(s=>s.Type==0 && s.Trigger==seq.Trigger).ToArray();
                    if(enabled && aim==null && target.IsGame && !engine.ForegroundOnly &&
                        rows.Any(s=>s.Steps.Exists(step=>Profile.IsMouse(step.Key)))){
                        aim=CaptureAim(target);
                        if(aim==null){
                            RejectStart("게임 화면 안에 커서를 두고 마우스 연속 키를 시작하세요.");
                            continue;
                        }
                        activity.Write("연속 키 조준",KeyName(seq.Trigger)+" · "+aim.Status);
                    }
                    foreach(var row in rows)
                        if(engine.IsSequenceRunning(row)!=enabled)engine.StartSequence(row,now);
                    if(idle){
                        RunStarted(now);
                        activity.Write("시작","연속 키 단독 실행 · "+RunInfo());
                    }
                    activity.Write("연속 키",KeyName(seq.Trigger)+(enabled ? " 시작" : " 해제"));
                    if(!Active){
                        FinishRun();
                        RecordStop("마지막 연속 키 해제");
                        activity.Write("중지","마지막 연속 키 해제 · "+TargetInfo());
                    }
                    refresh=true;
                }
                if(Active){
                    bool wasFocusPaused=engine.FocusPaused;
                    string previousHud=engine.HudStatus;
                    bool restoring=engine.RestorePending;
                    int updates=aim==null ? 0 : aim.Updates;
                    string positionStatus=aim==null ? "" : aim.PositionStatus;
                    bool useAim=aim!=null && !parking.Parked && !engine.ForegroundOnly;
                    if(!trayPaused && useAim)aim.Tick(now,engine);
                    engine.Tick(now,pause,useAim && aim.Waiting,trayPaused,ProtectingReturn);
                    if(engine.HudRequest==HudAction.Stop){
                        StopForDeath();
                        return;
                    }
                    bool nextPause=InputPaused(pause);
                    bool pauseChanged=paused!=nextPause;
                    paused=nextPause;
                    refresh|=previousHud!=engine.HudStatus || waitingForWindow!=engine.WaitingForWindow || recovering!=engine.RecoveryPending ||
                        (aim!=null && positionStatus!=aim.PositionStatus);
                    if(restoring && Active && !engine.RestorePending){
                        string detail=engine.RestoreReason+" · "+(target.Foreground ? "게임 활성" : "비활성 입력용 활성 알림 전달");
                        RecordRecovery(detail);
                        activity.Write("복구 후 입력",detail);
                    }
                    if(pauseChanged)activity.Write(paused ? "일시정지" : "재개",
                        ProtectingReturn ? "귀환 보호 중" : engine.WaitingForWindow ? engine.WaitStatus : engine.FocusPaused ? "게임 창 비활성" :
                        !paused && engine.SequenceCount>0 && (engine.RegularBlock!=null || pause) ? "연속 키 실행" :
                        engine.RegularBlock!=null ? engine.RegularBlock :
                        paused ? "잠시 멈춤 키" : recovering ? "자동 복구 완료" : waitingForWindow ? "활성 창 확인 완료" :
                        wasFocusPaused ? "게임 창 복귀" : previousHud!=engine.HudStatus ?
                        (engine.HudStatus==null ? "백그라운드 입력" : "사냥터 확인") : "일시정지 해제");
                    else if(previousHud!=engine.HudStatus && engine.HudStatus!=null)
                        activity.Write("화면 인식",engine.HudStatus);
                    if(aim!=null && aim.Updates!=updates){
                        activity.Write("조준",aim.Status+" · 창 위치 복원 완료");
                        QueueTaskbarRefresh();
                        refresh=true;
                    }
                    if(!trayPaused && !foreground && Active && !engine.ForegroundOnly && !engine.WaitingForWindow && autoPark.Checked && !keepVisible && !parking.Parked &&
                        target.IsGame && !target.Switching && (aim==null || aim.Delivered)){
                        ParkGame(true);
                        refresh=true;
                    }
                    refresh|=pauseChanged || wasFocusPaused!=engine.FocusPaused;
                }
                if(wasRunning && !Active){
                    RestoreGame("연속 키 중지");
                    keepVisible=false;
                    SetNote("연속 키를 중지했습니다.",false);
                }
                if(Active && receiver!=null && !receiver.IsDisposed)receiver.ShowSequences(profile,engine,now);
                if(refresh || wasRunning!=Active)UpdateView();
            }catch(Exception e){Fail(e);UpdateView();}
        }
    }
    internal static class Program
    {
        [STAThread] public static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var single=new System.Threading.Mutex(true,@"Local\KeyWindow.KeyboardOnly.1026",out first))
            {
                if (!first) { MessageBox.Show("창 지정 키 입력이 이미 실행 중입니다."); return; }
                try {
                    using(var main=new MainForm(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"KeyWindow.state"),Target.FindRunningGame)){
                        main.EnableTray();
                        main.Shown+=delegate{main.CheckForUpdates(false);};
                        Application.Run(main);
                    }
                }
                finally { single.ReleaseMutex(); }
            }
        }
    }
}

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
    internal sealed class ActionControl : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(Color.FromArgb(64,64,64));
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.FromArgb(146,146,146),
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class CaptionLabel : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Enabled){base.OnPaint(e);return;}
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.Silver,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
    }
    internal class Surface : Form
    {
        internal static readonly Color Back = Color.FromArgb(54,54,54);
        internal static readonly Color Block = Color.FromArgb(62,62,62);
        internal static readonly Color Edge = Color.FromArgb(80,80,80);
        internal static readonly Color Ink = Color.FromArgb(247,247,247);
        internal static readonly Color Muted = Color.FromArgb(209,209,209);
        internal static readonly Color Accent = Color.FromArgb(125,202,255);
        internal static readonly Color Amber = Color.FromArgb(255,196,123);
        static readonly Icon AppIcon=ReadIcon();

        static Icon ReadIcon()
        {
            using(var stream=typeof(Surface).Assembly.GetManifestResourceStream("KeyWindow.ico"))
                return stream==null ? null : new Icon(stream,32,32);
        }

        protected Surface()
        {
            BackColor=Back;
            ForeColor=Ink;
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
            int on=1;
            if(Environment.OSVersion.Version.Major>=6) DwmSetWindowAttribute(Handle,20,ref on,4);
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
        internal static Label Caption(Control parent, string text, int x, int y, int w, int h, Color color, int size=14, bool bold=false)
        {
            var label=new CaptionLabel { Text=text, Bounds=Box(x,y,w,h), ForeColor=color,
                TextAlign=ContentAlignment.MiddleLeft, Font=FontAt(size,bold), UseMnemonic=false, AutoEllipsis=true };
            parent.Controls.Add(label);
            return label;
        }
        internal static Button ActionButton(Control owner,string name,int x,int y,int w,int h,EventHandler handler)
        {
            var button = new ActionControl { Text=name, Bounds=Box(x,y,w,h), Font=FontAt(13,false),
                BackColor=Edge, ForeColor=Ink, FlatStyle=FlatStyle.Flat, Cursor=Cursors.Hand, UseVisualStyleBackColor=false };
            button.FlatAppearance.BorderSize=0;
            button.Click+=handler;
            owner.Controls.Add(button);
            return button;
        }
    }

    internal sealed class ReceiverForm : Surface
    {
        readonly Label held, last, count, recent, hint;
        readonly Label[] trigger=new Label[4],preview=new Label[4],status=new Label[4];
        readonly Queue<Keys> history=new Queue<Keys>();
        Profile displayed;
        KeySequence[] sequences;
        readonly HashSet<Keys> pressed=new HashSet<Keys>();
        int hits;
        protected override bool ShowWithoutActivation { get { return true; } }
        public ReceiverForm()
        {
            Text="테스트";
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
                var row=new Panel{Bounds=Box(16,178+61*i,448,56),BackColor=Block};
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
                    trigger[i].ForeColor=enabled ? Ink : Color.Silver;
                    preview[i].Text=s==null ? "—" : SequenceDialog.Preview(s.Steps);
                    preview[i].ForeColor=enabled ? Ink : Color.Silver;
                }
            }
            for(int i=0;i<sequences.Length;i++){
                var s=sequences[i];
                var progress=engine==null ? null : engine.Progress(s,now);
                if(!progress.HasValue){
                    status[i].Text=s==null ? "미지정" : s.Type==0 ? "준비" : "해제";
                    status[i].ForeColor=s!=null && s.Type==0 ? Accent : Color.Silver;
                    continue;
                }
                var p=progress.Value;
                string key=KeyName(s.Steps[p.Index].Key);
                string step=(p.Index+1)+"/"+s.Steps.Count+"  "+key;
                string action=p.Down ? step+" 누름" : "다음 "+step+"  ·  "+p.RemainingMs+" ms 대기";
                status[i].Text=(p.Paused ? "일시정지" : "반복 중")+"   "+action;
                status[i].ForeColor=p.Paused ? Amber : Accent;
            }
        }
        protected override void WndProc(ref Message m)
        {
            if ((m.Msg==0x100 || m.Msg==0x101) && held!=null)
            {
                Keys key=(Keys)m.WParam.ToInt32();
                if (m.Msg==0x100) {
                    pressed.Add(key); hits++;
                    if(history.Count==8)history.Dequeue();
                    history.Enqueue(key);
                    recent.Text=string.Join("  →  ",history.Select(KeyName));
                } else pressed.Remove(key);
                held.Text=pressed.Count==0 ? "—" : string.Join("   ", pressed.OrderBy(k=>k).Select(KeyName));
                count.Text="누름  "+hits+"회";
                last.Text=DateTime.Now.ToString("HH:mm:ss.fff")+"     "+KeyName(key)+(m.Msg==0x100 ? "  누름" : "  뗌");
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
    }

    internal sealed class MainForm : Surface
    {
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vkey);
        static bool Held(Keys k){return GetAsyncKeyState((int)k)<0;}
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
        readonly Button[] previews=new Button[4];
        readonly CheckBox random,background;
        readonly Choice window;
        readonly Button fresh,load,save,saveAs,game,demo,run;
        readonly Label state,meter,modified;
        readonly HashSet<Keys> pressed=new HashSet<Keys>();
        Profile profile;
        Target target;
        Engine engine;
        ReceiverForm receiver;
        AimSession aim;
        bool busy,paused,dirty,painting,valid,previousForeground,sampled;
        readonly string statePath;
        readonly ActivityLog activity;
        const int DesignWidth=660, DesignHeight=708;
        string path,folder,invalid,lastIni;
        long checkTargetAt;
        string notice;
        bool noticeError;
        bool Active {get{return engine!=null && engine.Running;}}
        public MainForm() : this(null) {}
        internal MainForm(string statePath) : this(statePath,null) {}
        internal MainForm(string statePath,Func<string,Target> startupFinder)
        {
            this.statePath=statePath;
            activity=new ActivityLog(statePath);
            activity.Write("앱 시작","KeyWindow "+Application.ProductVersion);
            SuspendLayout();
            FitScreen(DesignWidth,DesignHeight);
            editor=new Panel{Bounds=Box(0,0,DesignWidth,623),BackColor=Back};
            Controls.Add(editor);
            var g=new Frame(editor,"시작 키",14,6,106,149);
            start=KeyInput(g,"시작 키 1",12,24,82,21);
            for(int i=0;i<extraStarts.Length;i++)extraStarts[i]=KeyInput(g,"시작 키 "+(i+2),12,47+i*23,82,21);
            g=new Frame(editor,"종료 키",14,160,106,307);
            for(int i=0;i<stops.Length;i++)stops[i]=KeyInput(g,"종료 키 "+(i+1),12,24+i*23,82,21);
            g=new Frame(editor,"잠시 멈춤 키",14,472,106,148);
            for(int i=0;i<pauses.Length;i++)pauses[i]=KeyInput(g,"잠시 멈춤 키 "+(i+1),12,24+i*23,82,21);
            g=new Frame(editor,"동작 키  (체크한 키는 잠시 멈춤 키를 누르는 동안 멈춤)",130,6,516,323);
            Header(g,"멈춤",7,37);Header(g,"동작 키",46,72);Header(g,"동작 타입",126,123);
            Header(g,"반복(ms)",258,76);Header(g,"랜덤(ms)",342,76);Header(g,"지연(ms)",426,76);
            for(int i=0;i<rules.Length;i++){
                rules[i]=new RuleRow(g,i,Changed);
                HelpKey(rules[i].Key);
                tip.SetToolTip(rules[i].Delay,"시작 또는 일시정지 해제 후 첫 입력까지 기다리는 시간");
            }
            g=new Frame(editor,"연속 키",130,335,516,209);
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
            background=new CheckBox{Text="반복 중 다른 창에서도 실행 키 감지",Bounds=Box(14,173,247,26),Font=FontAt(13,false)};
            g.Controls.Add(background);
            background.CheckedChanged+=Changed;
            tip.SetToolTip(background,"기본은 대상 창에서만 감지합니다. 체크하면 일반 동작이 실행 중인 동안 다른 앱에서 누른 실행 키에도 반응합니다.");
            Caption(g,"실행 키로 시작·중지  ·  해제 시 순서 유지",265,172,245,27,Muted,12);
            g=new Frame(editor,"랜덤 모드",130,550,114,70);
            random=new CheckBox{Text="활성화",Bounds=Box(15,26,93,30)};
            g.Controls.Add(random);
            random.CheckedChanged+=Changed;
            g=new Frame(editor,"동작할 프로그램명",254,550,392,70);
            window=new Choice(g,"동작할 프로그램명",13,28,226,"디아블로 IV","Diablo IV");
            window.SelectedIndexChanged+=Changed;
            game=ActionButton(g,"게임 창 지정",250,24,128,34,ConnectGame);
            fresh=ActionButton(this,"새파일",14,633,60,39,delegate { FileCommand("new"); });
            load=ActionButton(this,"열기",78,633,60,39,delegate { FileCommand("open"); });
            save=ActionButton(this,"저장",142,633,60,39,delegate { FileCommand("save"); });
            saveAs=ActionButton(this,"다른 이름으로 저장",206,633,136,39,delegate { FileCommand("as"); });
            demo=ActionButton(this,"테스트",352,633,74,39,ShowReceiver);
            run=ActionButton(this,"반복 시작",432,633,131,39,delegate { if(Active)Stop("중지했습니다.","중지 버튼");else StartRun(Keys.None,clock.ElapsedMilliseconds); });
            ActionButton(this,"닫기",569,633,77,39,delegate {Close();});
            tip.SetToolTip(fresh,"Ctrl+N");tip.SetToolTip(load,"Ctrl+O");tip.SetToolTip(save,"Ctrl+S");tip.SetToolTip(saveAs,"Ctrl+Shift+S");
            tip.SetToolTip(run,"클릭하면 시작 좌표 없이 반복합니다. 좌표를 저장하려면 게임에서 시작 키를 누르세요.");
            state=Caption(this,"",15,679,92,23,Accent,13,true);
            meter=Caption(this,"",107,679,449,23,Muted,13);
            modified=Caption(this,"",558,679,88,23,Amber,12);
            modified.TextAlign=ContentAlignment.MiddleRight;
            folder=AppDomain.CurrentDomain.BaseDirectory;
            Display(Profile.Default(),null);
            SetNote("키 칸을 클릭하고 원하는 키를 누르세요. × 또는 우클릭으로 지웁니다. 게임에서는 일반 창 모드를 사용하세요.",false);
            if(statePath!=null)RestoreSession();
            // Resolve the restored profile once. Do not resume a previous input run.
            if(startupFinder!=null)SelectGame(startupFinder,true);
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
                SetNote("창 정보를 읽을 수 없어 기본 설정으로 시작했습니다.",true);
                return;
            }
            if(previous==null)return;
            Rectangle area=Screen.FromRectangle(new Rectangle(previous.Position,Size)).WorkingArea;
            FitScreen(DesignWidth,DesignHeight,area);
            StartPosition=FormStartPosition.Manual;
            Location=WindowSession.Fit(previous.Position,Size,area);
            if(previous.LastIni==null)return;
            lastIni=previous.LastIni;
            try{
                var previousProfile=Profile.Read(lastIni);
                Display(previousProfile,lastIni);
                activity.Write("설정 복원",Path.GetFileName(lastIni));
                if(!string.IsNullOrEmpty(previousProfile.ImportWarning))SetNote(previousProfile.ImportWarning,true);
            }
            catch(Exception e){
                activity.Write("오류","설정 복원 실패 · "+Path.GetFileName(lastIni)+" · "+e.Message);
                Display(Profile.Default(),null);
                SetNote("마지막 설정 파일을 열 수 없어 기본 설정으로 시작했습니다.  "+Path.GetFileName(lastIni),true);
            }
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if(statePath!=null){
                var bounds=WindowState==FormWindowState.Normal ? Bounds : RestoreBounds;
                try {
                    new WindowSession{Position=bounds.Location,LastIni=lastIni}.Save(statePath);
                }catch(Exception error){
                    activity.Write("오류","상태 저장 실패 · "+error.Message);
                    if(e.CloseReason==CloseReason.UserClosing)
                        MessageBox.Show("창 위치와 마지막 설정 경로를 저장하지 못했습니다.\n"+error.Message,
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
                timer.Dispose();tip.Dispose();
                if(Active || aim!=null)FinishRun();
                if(receiver!=null && !receiver.IsDisposed)receiver.Dispose();
            }
            base.Dispose(disposing);
        }
        void SessionChanged(object sender,Microsoft.Win32.SessionSwitchEventArgs e)
        {
            if(IsDisposed || !IsHandleCreated)return;
            if(InvokeRequired){BeginInvoke(new Action(delegate{SessionChanged(sender,e);}));return;}
            activity.Write("세션 변경",e.Reason.ToString());
            Stop("Windows 세션 변경으로 중지했습니다.");
        }
        void Header(Control p,string text,int x,int w){Caption(p,text,x,22,w,26,Ink,13);}
        IEnumerable<KeyField> ControlKeys()
        {
            return new[]{start}.Concat(extraStarts).Concat(stops).Concat(pauses).Concat(triggers);
        }
        // Ordered steps may reuse output keys. Only commands must stay distinct from those steps.
        string KeyConflict(Keys key,KeyField current,bool step,int editing=-1)
        {
            var fields=ControlKeys();
            if(!step)fields=fields.Concat(rules.Select(r=>r.Key));
            foreach(var f in fields)
                if(f!=current && Profile.Overlaps(f.Value,key))return f.AccessibleName;
            if(!step && !rules.Any(r=>r.Key==current))
                for(int i=0;i<steps.Length;i++)
                    if(i!=editing && steps[i].Any(s=>Profile.Overlaps(s.Key,key)))return "연속 키 "+(i+1)+" 단계";
            return null;
        }
        void HelpKey(KeyField k)
        {
            k.AttachHelp(tip);
            k.AcceptKey=delegate(Keys key){
                string other=KeyConflict(key,k,false);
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
            b.ForeColor=empty || modes[i].SelectedIndex==1 ? Color.FromArgb(185,185,185) : Ink;
            tip.SetToolTip(b,empty ? "클릭하여 입력할 키와 대기 시간을 추가합니다." : text);
        }
        void EditSequence(int i)
        {
            if(Active)return;
            busy=true;
            try{
                using(var d=new SequenceDialog(i+1,triggers[i].Value,steps[i],
                    (key,step)=>KeyConflict(key,triggers[i],step,i))){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    steps[i]=d.Result.Steps;
                    triggers[i].Value=d.Result.Trigger;
                    Changed(null,EventArgs.Empty);
                }
            }finally{busy=false;ResetSample();}
        }
        void ClearSequence(int i)
        {
            if(Active)return;
            if(steps[i].Count>0 && MessageBox.Show(this,"연속 키 "+(i+1)+"의 실행 키와 순서를 모두 지울까요?","연속 키 지우기",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            steps[i].Clear();
            modes[i].SelectedIndex=0;
            triggers[i].Value=Keys.None;
            Changed(null,EventArgs.Empty);
        }
        internal void Display(Profile p,string file)
        {
            if(Active)throw new InvalidOperationException("실행을 중지한 뒤 설정을 변경하세요.");
            if(p.Window!="디아블로 IV" && p.Window!="Diablo IV")throw new InvalidDataException("디아블로 IV 또는 Diablo IV용 프로필을 선택하세요.");
            p.Validate();
            ResetBinding("프로필 변경");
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
                var all=p.Rules.Concat(p.DisabledRules).ToArray();
                for(int i=0;i<rules.Length;i++){
                    var rule=all.FirstOrDefault(r=>r.Slot==i+1) ?? all.Skip(i).FirstOrDefault(r=>r.Slot==0);
                    rules[i].Load(rule,rule!=null && p.DisabledRules.Contains(rule));
                    rules[i].SetAvailability(p.RandomEnabled);
                }
                for(int i=0;i<steps.Length;i++){
                    var s=p.Sequences.FirstOrDefault(r=>r.Slot==i+1) ?? p.Sequences.Skip(i).FirstOrDefault(r=>r.Slot==0);
                    triggers[i].Value=s==null ? Keys.None : s.Trigger;
                    steps[i]=s==null ? new List<SequenceStep>() : new List<SequenceStep>(s.Steps);
                    modes[i].SelectedIndex=s==null || s.Type==0 ? 0 : 1;
                    RefreshPreview(i);
                }
                window.SelectedItem=p.Window;
                random.Checked=p.RandomEnabled;
                background.Checked=p.BackgroundTriggers;
                valid=true;invalid=null;dirty=false;
            }finally{painting=false;}
            if(p.ConvertedSequenceHold)
                SetNote("이전 연속 키의 ‘누르고있기’를 ‘해제’로 불러왔습니다. 입력 순서와 대기 시간은 유지했습니다.",false);
            else SetNote("게임 창을 지정한 뒤 시작 키 또는 연속 실행 키를 누르세요. ‘테스트’에서 먼저 확인할 수 있습니다.",false);
            UpdateView();
        }
        internal Profile ReadEditor()
        {
            var starts=new[]{start}.Concat(extraStarts).Select(k=>k.Value).Where(k=>k!=Keys.None).ToArray();
            var p=new Profile{Name=Text,Start=starts.FirstOrDefault(),Window=window.Text,RandomEnabled=random.Checked,
                BackgroundTriggers=background.Checked,MinPress=profile.MinPress,MaxPress=profile.MaxPress,IsLegacy=profile.IsLegacy};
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
            if(!dirty)activity.Write("설정 변경","현재 프로필 편집");
            dirty=true;
            if(sender==window && target!=null && !target.Demo)ResetBinding("대상 프로그램 변경");
            if(engine!=null)engine=null;
            ResetSample();
            foreach(var row in rules)row.SetAvailability(random.Checked);
            for(int i=0;i<steps.Length;i++)RefreshPreview(i);
            try{
                profile=ReadEditor();
                valid=true;invalid=null;
                SetNote("설정을 적용했습니다. 종료 키는 지정한 게임 창이나 테스트 창이 활성 상태일 때만 작동합니다.",false);
            }catch(InvalidDataException e){
                valid=false;invalid=e.Message;
                SetNote(invalid,true);
            }
            UpdateView();
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(!busy && !Active){
                if(keyData==(Keys.Control|Keys.N)){FileCommand("new");return true;}
                if(keyData==(Keys.Control|Keys.O)){FileCommand("open");return true;}
                if(keyData==(Keys.Control|Keys.S)){FileCommand("save");return true;}
                if(keyData==(Keys.Control|Keys.Shift|Keys.S)){FileCommand("as");return true;}
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void FileCommand(string cmd)
        {
            if(Active || busy)return;
            busy=true;
            try{
                if(cmd=="save" || cmd=="as"){SaveFile(cmd=="as");return;}
                if(!DiscardOrSave())return;
                if(cmd=="new"){Display(Profile.Empty(),null);activity.Write("새 설정","빈 프로필 생성");return;}
                using(var d=new OpenFileDialog{Filter="INPUT 설정 (*.ini)|*.ini",Title="설정 열기",RestoreDirectory=true,InitialDirectory=folder}){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    var next=Profile.Read(d.FileName);
                    Display(next,d.FileName);
                    activity.Write("설정 열기",Path.GetFileName(d.FileName)+(next.IsLegacy ? " · 기존 INPUT 형식" : ""));
                    if(!string.IsNullOrEmpty(next.ImportWarning)){
                        activity.Write("설정 경고",next.ImportWarning);
                        SetNote("일부 동작을 제외했습니다. 원본은 보존되며 새 이름으로 저장합니다.",true);
                        MessageBox.Show(this,next.ImportWarning+"\n\n새 이름으로 저장하세요. 원본은 변경되지 않습니다.","INI 가져오기",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    }
                }
            }catch(Exception e){activity.Write("오류","설정 열기 실패 · "+e.Message);SetNote(e.Message,true);}
            finally{busy=false;ResetSample();UpdateView();}
        }
        internal void WriteFile(string file)
        {
            var copy=ReadEditor();
            copy.Save(file);
            activity.Write("설정 저장",Path.GetFileName(file));
            path=Path.GetFullPath(file);
            lastIni=path;
            folder=Path.GetDirectoryName(path);
            profile=copy;
            Text=Path.GetFileNameWithoutExtension(path);
            dirty=false;valid=true;invalid=null;
            SetNote(Path.GetFileName(path)+" 저장 완료",false);
            UpdateView();
        }
        bool SaveFile(bool choose)
        {
            try{
                string file=path;
                if(choose || file==null || profile.IsLegacy){
                    using(var d=new SaveFileDialog{DefaultExt="ini",AddExtension=true,Filter="INPUT 설정 (*.ini)|*.ini",
                        Title="설정 저장",OverwritePrompt=true,InitialDirectory=profile.IsLegacy ? AppDomain.CurrentDomain.BaseDirectory : folder,
                        FileName=Text+".ini",RestoreDirectory=true}){
                        if(d.ShowDialog(this)!=DialogResult.OK)return false;
                        file=d.FileName;
                    }
                }
                WriteFile(file);
                return true;
            }catch(Exception e){
                activity.Write("오류","설정 저장 실패 · "+e.Message);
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
            Stop("중지했습니다.","헬퍼 종료 요청");
            if(e.CloseReason==CloseReason.UserClosing && !DiscardOrSave()){
                activity.Write("종료 취소","설정 편집으로 복귀");
                e.Cancel=true;busy=false;ResetSample();timer.Start();
            }
        }
        void ResetSample(){sampled=false;pressed.Clear();}
        string TargetInfo()
        {
            return target==null ? "대상 미지정" :
                target.Name+" PID="+target.Pid+" HWND=0x"+target.Window.ToInt64().ToString("X");
        }
        void ResetBinding(string reason)
        {
            if(target!=null)activity.Write("창 지정 해제",reason+" · "+TargetInfo());
            aim=null;target=null;engine=null;ResetSample();
            if(receiver!=null && !receiver.IsDisposed)receiver.Close();
            receiver=null;
        }
        void ShowReceiver(object sender,EventArgs args)
        {
            if(Active)return;
            ResetBinding("테스트 창 선택");
            try{
                receiver=new ReceiverForm{StartPosition=FormStartPosition.Manual};
                Rectangle area=Screen.FromControl(this).WorkingArea;
                int x=Right+8;
                if(x+receiver.Width>area.Right)x=Math.Max(area.Left,Left-receiver.Width-8);
                receiver.Location=new Point(x,Math.Max(area.Top,Math.Min(Top,area.Bottom-receiver.Height)));
                receiver.Show(this);
                target=Target.ForTest(receiver.Handle);
                activity.Write("창 지정","테스트 창 열기 · "+TargetInfo());
                SetNote("테스트 창을 클릭하고 시작 키 또는 연속 실행 키를 눌러 보세요. 입력은 테스트 창으로만 보냅니다.",false);
            }catch(Exception e){
                activity.Write("오류","테스트 창 열기 실패 · "+e.Message);
                ResetBinding("테스트 창 오류");SetNote(e.Message,true);
            }
            UpdateView();
        }
        void ConnectGame(object sender,EventArgs args)
        {
            SelectGame(Target.FindGame,false);
        }
        void SelectGame(Func<string,Target> finder,bool startup)
        {
            if(Active)return;
            bool keepNotice=startup && (noticeError || profile.ConvertedSequenceHold);
            string source=startup ? "자동" : "수동";
            ResetBinding("게임 창 재지정");
            try{
                target=finder(startup ? profile.Window : window.Text);
                activity.Write("창 지정",source+" · "+TargetInfo());
                if(!keepNotice){
                    if(target==null)SetNote("게임이 실행되면 ‘게임 창 지정’을 누르세요.",false);
                    else if(!target.Demo && OriginalRunning())SetNote("기존 INPUT을 종료한 뒤 시작하세요.",true);
                    else if(startup)SetNote("게임 창 자동 지정 완료  ·  게임에서 조준할 곳에 커서를 두고 시작 키를 누르세요.  "+string.Join(" / ",profile.StartKeys.Select(KeyName)),false);
                    else SetNote("일반 창에서 조준할 곳에 커서를 놓고 시작 키를 누르세요. Alt+Tab 후 다른 앱 위로 커서를 옮기세요.",false);
                }
            }catch(Exception e){
                activity.Write("오류",source+" 창 지정 실패 · "+e.Message);
                ResetBinding("게임 창 지정 실패");
                if(!keepNotice)SetNote(e.Message,true);
            }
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
            if(busy || target==null)return false;
            if(!valid)return RejectStart(invalid);
            if(!target.Valid || target.Hidden || target.Hung)
                return RejectStart("대상 창 상태를 확인하고 다시 시작하세요.");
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
        bool StartRun(Keys startKey,long now)
        {
            if((Active && !engine.SequenceOnly) || !CanStart())return false;
            bool fromKey=startKey!=Keys.None;
            try{
                if(profile.Rules.Count==0)
                    return RejectStart("실행할 동작 키를 지정하세요. 연속 키는 해당 실행 키를 누르면 바로 시작합니다.");
                aim=fromKey ? AimSession.Capture(target) : null;
                if(fromKey && target.IsGame && aim==null)
                    return RejectStart("최대화를 풀고 일반 창 안에서 시작 키를 누르세요. 좌표 없이 실행하려면 ‘반복 시작’을 누르세요.");
                if(!Active)engine=new Engine(target,profile);
                engine.Start(now,aim!=null && aim.Waiting);
                activity.Write("시작",(fromKey ? KeyName(startKey) : "반복 시작 버튼")+" · "+TargetInfo()+
                    " · "+Text+(aim==null ? "" : " · "+aim.Status));
                UpdateView();
                return true;
            }catch(Exception e){Fail(e);UpdateView();return false;}
        }
        void FinishRun()
        {
            var session=aim;
            aim=null;
            Exception releaseError=null;
            try { if(Active)engine.Stop(); }
            catch(Exception e){releaseError=e;}
            try { if(session!=null)session.Restore(); }
            catch(Exception e){
                if(releaseError==null)throw;
                throw new InvalidOperationException(releaseError.Message+" "+e.Message,releaseError);
            }
            if(releaseError!=null)throw releaseError;
        }
        void Stop(string message,string reason=null)
        {
            if (Active)
            {
                try {
                    FinishRun();
                    activity.Write("중지",(reason ?? message)+" · "+TargetInfo());
                    SetNote(message,false);
                }
                catch (Exception e) { Fail(new InvalidOperationException((reason ?? message)+" · "+e.Message,e)); }
            }
            UpdateView();
        }
        void Fail(Exception e)
        {
            string reason=e.Message;
            if (Active || aim!=null)
            {
                try { FinishRun(); }
                catch (Exception release) { reason+=" "+release.Message; }
            }
            // A notification timeout or a temporary title change does not change window ownership.
            // Stop the run in either case. Never look for a replacement window or resume on a held key.
            bool keep=target!=null && target.StillOwned;
            activity.Write("오류",e.GetType().Name+" · "+reason+" · "+TargetInfo());
            if(keep){
                engine=null;
                paused=false;
                ResetSample();
            }else ResetBinding("대상 창 종료 또는 소유자 변경");
            activity.Write("중지",reason+(keep ? " · 창 지정 유지" : " · 대상 미지정"));
            SetNote("중지  ·  "+reason,true);
        }
        void SetNote(string s,bool error)
        {
            notice=s;
            noticeError=error;
            UpdateMeter();
        }
        void UpdateMeter()
        {
            string label=target==null ? "‘게임 창 지정’ 또는 ‘테스트’를 선택하세요." :
                target.Name+"  ·  "+((sampled ? previousForeground : target.Foreground) ? "활성" : "비활성");
            if(Active && aim!=null)label+="    ·    "+aim.Status;
            bool error=!Active && noticeError;
            meter.ForeColor=error ? Amber : Muted;
            meter.Text=error ? notice : label;
            string hint=Active || string.IsNullOrEmpty(notice) ? label : notice;
            if(tip.GetToolTip(meter)!=hint)tip.SetToolTip(meter,hint);
        }
        void UpdateView()
        {
            bool ready=target!=null,running=Active;
            if(!running)paused=false;
            string stop=valid ? KeyName(profile.Stops[0]) : "";
            state.Text=running ? paused ? "일시정지" : engine.SequenceOnly ? "연속 실행 중" : "실행 중" :
                !valid ? "설정 확인" : ready ? "준비" : "대상 미지정";
            state.ForeColor=running ? Accent : !valid ? Amber : Muted;
            modified.Text=dirty ? "저장 안 됨" : "";
            if(!valid)SetNote(invalid,true);
            else UpdateMeter();
            editor.Enabled=fresh.Enabled=load.Enabled=save.Enabled=saveAs.Enabled=demo.Enabled=!running;
            run.Enabled=running || (ready && valid);
            run.Text=running ? "중지  ("+stop+")" : "반복 시작";
            run.BackColor=running ? Color.FromArgb(159,72,47):ready ? Color.FromArgb(0,103,175) : Edge;
            game.BackColor=ready && !target.Demo ? Color.FromArgb(50,94,125) : Edge;
            demo.BackColor=ready && target.Demo ? Color.FromArgb(50,94,125) : Edge;
            if(!running && receiver!=null && !receiver.IsDisposed)receiver.ShowSequences(valid ? profile : null,null,0);
        }
        void Pulse(object sender,EventArgs args)
        {
            if(busy || target==null)return;
            SampleControls(target.Foreground,Held,clock.ElapsedMilliseconds);
        }
        internal void SampleControls(bool foreground,Func<Keys,bool> held,long now)
        {
            if(busy || target==null)return;
            try{
                if(!Active && now>=checkTargetAt){
                    checkTargetAt=now+120;
                    if(!target.StillOwned){
                        ResetBinding("대상 창 종료 또는 소유자 변경");
                        SetNote("대상 창이 닫혔거나 변경되었습니다. 창을 다시 지정하세요.",true);UpdateView();return;
                    }
                }
                if(!valid)return;
                bool canTrigger=foreground || (Active && !engine.SequenceOnly && profile.BackgroundTriggers);
                bool sameContext=sampled && previousForeground==foreground;
                bool focusChanged=sampled && !sameContext;
                bool refresh=!sameContext;
                Keys startKey=Keys.None,stopKey=Keys.None;
                var down=new HashSet<Keys>();
                // On focus return, remember held keys without treating them as new presses.
                // The background option applies only to sequence triggers.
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
                }
                foreach(var s in profile.Sequences)
                    if(s.Type==0 && canTrigger && held(s.Trigger))down.Add(s.Trigger);
                var last=new HashSet<Keys>(pressed);
                pressed.Clear();pressed.UnionWith(down);
                previousForeground=foreground;sampled=true;
                bool pause=foreground && profile.Pauses.Any(held);
                // Focus can change between polling the window and reading the keyboard.
                if(stopKey!=Keys.None && (!target.IsGame || target.Foreground)){
                    if(Active)Stop(KeyName(stopKey)+" 키로 중지했습니다.");
                    else if(refresh)UpdateView();
                    return;
                }
                bool wasRunning=Active;
                if(focusChanged && wasRunning)activity.Write("창 전환",foreground ? "대상 활성" : "대상 비활성");
                if(startKey!=Keys.None && !pause && (!Active || engine.SequenceOnly) && !StartRun(startKey,now))return;
                if(target==null)return;
                foreach(var seq in profile.Sequences){
                    if(seq.Type!=0)continue;
                    if(!sameContext || !down.Contains(seq.Trigger) || last.Contains(seq.Trigger))continue;
                    if(pause && (!Active || !engine.IsSequenceRunning(seq)))continue;
                    bool idle=!Active;
                    if(idle){
                        if(!CanStart())return;
                        engine=new Engine(target,profile);
                    }
                    engine.StartSequence(seq,now);
                    bool enabled=engine.IsSequenceRunning(seq);
                    if(idle){
                        activity.Write("시작","연속 키 단독 실행 · "+TargetInfo()+" · "+Text);
                    }
                    activity.Write("연속 키",KeyName(seq.Trigger)+(enabled ? " 시작" : " 해제"));
                    if(!Active)activity.Write("중지","마지막 연속 키 해제 · "+TargetInfo());
                    refresh=true;
                }
                if(Active){
                    bool pauseChanged=paused!=pause;
                    int updates=aim==null ? 0 : aim.Updates;
                    paused=pause;
                    if(aim!=null)aim.Tick(now,engine);
                    engine.Tick(now,paused,aim!=null && aim.Waiting);
                    if(pauseChanged)activity.Write(paused ? "일시정지" : "재개",paused ? "잠시 멈춤 키" : "일시정지 해제");
                    if(aim!=null && aim.Updates!=updates){
                        activity.Write("조준",aim.Status+" · 창 위치 복원 완료");
                        refresh=true;
                    }
                    refresh|=pauseChanged;
                }
                if(wasRunning && !Active)SetNote("연속 키를 중지했습니다.",false);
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
                try { Application.Run(new MainForm(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"KeyWindow.state"),Target.FindRunningGame)); }
                finally { single.ReleaseMutex(); }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace KeyWindow
{
    // A focused key field records a single physical key, including Tab, Escape and Delete.
    internal sealed class KeyField : Control
    {
        Keys value;
        bool armed,hover,globalStop;
        ToolTip helpTip;
        internal bool GlobalStop
        {
            get {return globalStop;}
            set {
                if(globalStop==value)return;
                globalStop=value;
                AccessibleDescription=value ? "다른 창에서도 작동하는 전역 종료 키" : null;
                RefreshHelp();
                Invalidate();
            }
        }
        internal event EventHandler Edited;
        internal Func<Keys,bool> AcceptKey;
        internal Keys Value
        {
            get { return value; }
            set
            {
                if (this.value==value)return;
                this.value=value;
                Text=value==Keys.None ? "" : Profile.KeyName(value);
                RefreshHelp();
                Invalidate();
                if(Edited!=null)Edited(this,EventArgs.Empty);
            }
        }
        internal KeyField(Control parent,string name,int x,int y,int width,int height)
        {
            SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);
            AccessibleName=name;
            AccessibleRole=AccessibleRole.Text;
            Bounds=Surface.Box(x,y,width,height);
            TabStop=true;
            Cursor=Cursors.Hand;
            Font=Surface.FontAt(13,false);
            parent.Controls.Add(this);
        }
        internal void AttachHelp(ToolTip tip)
        {
            helpTip=tip;
            RefreshHelp();
        }
        void RefreshHelp()
        {
            if(helpTip==null)return;
            string hint=globalStop ? AccessibleDescription : "클릭 후 원하는 키를 누르세요. × 또는 우클릭으로 지웁니다.";
            helpTip.SetToolTip(this,value==Keys.None ? hint : Profile.FullKeyName(value)+"  ·  "+hint);
        }
        const int ClearWidth=20;
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(armed ? Color.FromArgb(47,82,108) : hover ? Color.FromArgb(97,97,97) : Surface.Edge);
            string s=armed ? "키 입력" : Text;
            bool clear=Enabled && !armed && value!=Keys.None;
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics,s,Font,new Rectangle(3,0,Width-(clear ? ClearWidth+3 : 6),Height),
                Enabled ? Surface.Ink : Color.Silver,flags);
            if(clear)
                TextRenderer.DrawText(e.Graphics,"×",Font,new Rectangle(Width-ClearWidth,0,ClearWidth,Height),
                    Color.LightGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            if(globalStop)ControlPaint.DrawBorder(e.Graphics,ClientRectangle,Color.FromArgb(255,99,99),ButtonBorderStyle.Solid);
            else if(Focused)ControlPaint.DrawBorder(e.Graphics,ClientRectangle,armed ? Surface.Accent : Color.Silver,ButtonBorderStyle.Solid);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if(e.Button==MouseButtons.Right || (e.Button==MouseButtons.Left && !armed && value!=Keys.None && e.X>=Width-ClearWidth)){
                armed=false;
                Value=Keys.None;
            }else if(e.Button==MouseButtons.Left)armed=true;
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){armed=false;base.OnLostFocus(e);Invalidate();}
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            Keys key=keyData&Keys.KeyCode;
            if(!armed && (key==Keys.Tab || (keyData&Keys.Modifiers)!=0))
                return base.ProcessCmdKey(ref msg,keyData);
            long bits=msg.LParam.ToInt64();
            if((bits&0x40000000)!=0)return true;
            if(!armed && (key==Keys.Enter || key==Keys.Space)){armed=true;Invalidate();return true;}
            bool right=(bits&0x1000000)!=0;
            if(key==Keys.ShiftKey)key=((bits>>16)&255)==54 ? Keys.RShiftKey : Keys.LShiftKey;
            if(key==Keys.ControlKey)key=right ? Keys.RControlKey : Keys.LControlKey;
            if(key==Keys.Menu)key=right ? Keys.RMenu : Keys.LMenu;
            if(Profile.IsSupported(key)){
                armed=false;
                if(key==Value || AcceptKey==null || AcceptKey(key))Value=key;
                Invalidate();
            }else System.Media.SystemSounds.Beep.Play();
            return true;
        }
    }

    internal sealed class TimeField : TextBox
    {
        internal TimeField(Control parent,string name,int x,int y,int width)
        {
            AccessibleName=name;
            Font=Surface.FontAt(14,false);
            BackColor=Surface.Edge;
            ForeColor=Surface.Ink;
            BorderStyle=BorderStyle.FixedSingle;
            MaxLength=8;
            TextAlign=HorizontalAlignment.Right;
            Text="0";
            Bounds=Surface.Box(x,y,width,25);
            parent.Controls.Add(this);
            Enter+=delegate { BeginInvoke((MethodInvoker)delegate { if(!IsDisposed && Focused)SelectAll(); }); };
        }
        internal int Milliseconds
        {
            get
            {
                int v;
                if (string.IsNullOrWhiteSpace(Text))return 0;
                if(!int.TryParse(Text.Trim(),out v)||v<0||v>86400000)
                    throw new InvalidDataException(AccessibleName+" 값은 0~86400000 ms 범위로 입력하세요.");
                return v;
            }
            set {Text=value.ToString();}
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if(!char.IsControl(e.KeyChar) && (e.KeyChar<'0'||e.KeyChar>'9'))e.Handled=true;
            base.OnKeyPress(e);
        }
        protected override void OnReadOnlyChanged(EventArgs e)
        {
            base.OnReadOnlyChanged(e);
            BackColor=ReadOnly ? Color.FromArgb(65,65,65) : Surface.Edge;
            ForeColor=ReadOnly ? Color.FromArgb(164,164,164) : Surface.Ink;
            TabStop=!ReadOnly;
        }
    }

    internal sealed class Frame : Panel
    {
        readonly string title;
        internal Frame(Control owner,string caption,int x,int y,int w,int h)
        {
            DoubleBuffered=true;
            Bounds=Surface.Box(x,y,w,h);
            title=caption;
            AccessibleName=caption;
            owner.Controls.Add(this);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using(var pen=new Pen(Color.FromArgb(100,100,100)))e.Graphics.DrawRectangle(pen,0,10,Width-1,Height-11);
            TextRenderer.DrawText(e.Graphics," "+title+" ",Font,new Point(7,0),Surface.Ink,BackColor,TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class Choice : ComboBox
    {
        internal Choice(Control parent,string name,int x,int y,int w,params string[] items)
        {
            AccessibleName=name;
            Bounds=Surface.Box(x,y,w,25);
            DrawMode=DrawMode.OwnerDrawFixed;
            ItemHeight=Surface.Px(19);
            DropDownStyle=ComboBoxStyle.DropDownList;
            BackColor=Color.FromArgb(61,61,61);
            ForeColor=Surface.Ink;
            FlatStyle=FlatStyle.Flat;
            Items.AddRange(items);
            SelectedIndex=0;
            parent.Controls.Add(this);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if(e.Index<0)return;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(selected ? Color.FromArgb(44,100,154):BackColor))
                e.Graphics.FillRectangle(b,e.Bounds);
            TextRenderer.DrawText(e.Graphics,Items[e.Index].ToString(),Font,e.Bounds,Enabled ? ForeColor : Color.Silver,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // The native drop-down list still owns selection, focus and keyboard navigation.
            bool print=(m.Msg==0x317 || m.Msg==0x318) && m.WParam!=IntPtr.Zero;
            if(!IsHandleCreated || (m.Msg!=0xF && !print))return;
            using(var g=print ? Graphics.FromHdc(m.WParam) : Graphics.FromHwnd(Handle)){
                using(var brush=new SolidBrush(BackColor))g.FillRectangle(brush,ClientRectangle);
                Color border=Focused ? Surface.Accent : Color.FromArgb(100,100,100);
                using(var p=new Pen(border)){
                    g.DrawRectangle(p,0,0,Width-1,Height-1);
                    g.DrawLine(p,Width-23,0,Width-23,Height-1);
                }
                int mid=Height/2;
                using(var p=new Pen(Enabled ? Surface.Ink : Color.Silver))
                    g.DrawLines(p,new[]{new Point(Width-16,mid-2),new Point(Width-12,mid+2),new Point(Width-8,mid-2)});
                TextRenderer.DrawText(g,Text,Font,new Rectangle(3,0,Width-25,Height),Enabled ? Surface.Ink : Color.Silver,
                    TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
            }
        }
    }

    internal sealed class RuleRow
    {
        int pressMs;
        internal CheckBox Pause;
        internal KeyField Key;
        internal Choice Type;
        internal TimeField Interval,Random,Delay;
        internal RuleRow(Control parent,int index,EventHandler change)
        {
            int y=51+index*29;
            string n="동작 "+(index+1)+" ";
            Pause=new CheckBox{AccessibleName=n+"멈춤",Bounds=Surface.Box(12,y,28,25),CheckAlign=ContentAlignment.MiddleCenter};
            parent.Controls.Add(Pause);
            Key=new KeyField(parent,n+"키",48,y,72,25);
            Type=new Choice(parent,n+"타입",128,y,124,"반복","누르고있기","아무것도 안함");
            Interval=new TimeField(parent,n+"반복",260,y,74);
            Random=new TimeField(parent,n+"랜덤",344,y,74);
            Delay=new TimeField(parent,n+"지연",428,y,74);
            Key.Edited+=delegate {
                if(Key.Value!=Keys.None && Type.SelectedIndex==0 && (Interval.Text=="0" || Interval.Text==""))Interval.Text="500";
                change(Key,EventArgs.Empty);
            };
            Type.SelectedIndexChanged+=delegate {
                if(Type.SelectedIndex==0 && Key.Value!=Keys.None && (Interval.Text=="0" || Interval.Text==""))Interval.Text="500";
                change(Type,EventArgs.Empty);
            };
            Pause.CheckedChanged+=change;
            Interval.TextChanged+=change;
            Random.TextChanged+=change;
            Delay.TextChanged+=change;
        }
        internal void SetAvailability(bool random)
        {
            Interval.ReadOnly=Type.SelectedIndex!=0;
            Random.ReadOnly=Type.SelectedIndex!=0 || !random;
            Delay.ReadOnly=Type.SelectedIndex==2;
        }
        internal void Load(KeyRule r,bool disabled)
        {
            pressMs=r==null ? 0 : r.PressMs;
            Pause.Checked=r!=null && r.Pause;
            Type.SelectedIndex=disabled ? 2 : r!=null && r.Hold ? 1 : 0;
            Key.Value=r==null ? Keys.None : r.Key;
            Interval.Milliseconds=r==null ? 0 : r.Interval;
            Random.Milliseconds=r==null ? 0 : r.RandomMs;
            Delay.Milliseconds=r==null ? 0 : r.Delay;
        }
        internal void Read(Profile p,int slot)
        {
            if(Key.Value==Keys.None)return;
            var r=new KeyRule{Slot=slot,Key=Key.Value,Pause=Pause.Checked,Hold=Type.SelectedIndex==1,
                Interval=Interval.Milliseconds,RandomMs=Random.Milliseconds,Delay=Delay.Milliseconds,PressMs=pressMs};
            (Type.SelectedIndex==2 ? p.DisabledRules : p.Rules).Add(r);
        }
    }

    internal sealed class SequenceDialog : Surface
    {
        sealed class StepLine
        {
            internal Label Index;
            internal KeyField Key;
            internal TimeField Wait;
            internal Button Up,Down,Remove;
            internal IEnumerable<Control> Controls {get{return new Control[]{Index,Key,Wait,Up,Down,Remove};}}
        }
        readonly List<StepLine> lines=new List<StepLine>();
        readonly ToolTip tip=new ToolTip();
        readonly Panel rows;
        readonly KeyField trigger;
        readonly Label message;
        readonly Button add;
        readonly int slot;
        internal KeySequence Result {get;private set;}
        internal static string Preview(IEnumerable<SequenceStep> steps)
        {
            return string.Join("  →  ",steps.Select(s=>KeyName(s.Key)+(s.WaitMs==0 ? "" : " · "+s.WaitMs+" ms")));
        }
        readonly Func<Keys,bool,string> conflict;
        bool Accept(Keys key,bool step)
        {
            string other=conflict==null ? null : conflict(key,step);
            if(other==null && step && Profile.Overlaps(trigger.Value,key))other="현재 실행 키";
            if(other==null && !step && lines.Any(l=>Profile.Overlaps(l.Key.Value,key)))other="현재 연속 키의 단계";
            message.ForeColor=other==null ? Muted : Amber;
            message.Text=other==null ? "입력 칸을 클릭하고 키를 누르세요." :
                "키 중복  ·  "+KeyName(key)+" 키는 ‘"+other+"’에서 이미 사용 중입니다.";
            return other==null;
        }
        internal SequenceDialog(int index,Keys key,IList<SequenceStep> steps,Func<Keys,bool,string> conflict=null)
        {
            this.conflict=conflict;
            slot=index;
            Text="연속 키 "+index+" 편집";
            FitScreen(460,464);
            StartPosition=FormStartPosition.CenterParent;
            Caption(this,"실행 키",16,13,75,28,Ink,14,true);
            trigger=new KeyField(this,"연속 실행 키",92,14,72,26);
            trigger.AttachHelp(tip);
            trigger.Value=key;
            trigger.AcceptKey=k=>Accept(k,false);
            Caption(this,"동작 타입은 한 줄 전체에 적용됩니다.",176,10,272,33,Muted,12);
            Caption(this,"순서",17,57,46,24,Muted,13);
            Caption(this,"동작 키",67,57,78,24,Muted,13);
            Caption(this,"뗀 후 대기 (ms)",152,57,136,24,Muted,13);
            Caption(this,"순서 변경",288,57,124,24,Muted,13);
            rows=new Panel{Bounds=Box(12,84,436,267),BackColor=Back,AutoScroll=true};
            Controls.Add(rows);
            add=ActionButton(this,"+  단계 추가",16,360,132,32,delegate { AddLine(Keys.None,0); });
            Caption(this,"최대 32단계  ·  마지막 대기 후 처음부터 반복",156,358,292,36,Muted,12);
            message=Caption(this,"입력 칸을 클릭하고 키를 누르세요.",16,401,220,49,Muted,13);
            message.TextChanged+=delegate {tip.SetToolTip(message,message.Text);};
            ActionButton(this,"확인",250,407,94,38,Commit).BackColor=Color.FromArgb(0,101,175);
            var cancel=ActionButton(this,"취소",351,407,94,38,delegate {DialogResult=DialogResult.Cancel;});
            CancelButton=cancel;
            foreach(var step in steps)AddLine(step.Key,step.WaitMs);
            if(lines.Count==0){AddLine(Keys.None,300);AddLine(Keys.None,0);}
            rows.AutoScrollPosition=Point.Empty;
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)tip.Dispose();
            base.Dispose(disposing);
        }
        internal void AddLine(Keys key,int wait)
        {
            if(lines.Count>=32)return;
            var line=new StepLine();
            line.Index=Caption(rows,"",4,0,41,26,Muted,13,true);
            line.Key=new KeyField(rows,"동작 키",55,0,72,26);
            line.Key.AttachHelp(tip);
            line.Key.Value=key;
            line.Key.AcceptKey=k=>Accept(k,true);
            line.Wait=new TimeField(rows,"단계 대기",140,0,119);
            line.Wait.Milliseconds=wait;
            line.Up=ActionButton(rows,"↑",276,0,37,26,delegate { MoveLine(line,-1); });
            line.Down=ActionButton(rows,"↓",318,0,37,26,delegate { MoveLine(line,1); });
            line.Remove=ActionButton(rows,"삭제",360,0,53,26,delegate {
                lines.Remove(line);
                foreach(var c in line.Controls)c.Dispose();
                PositionSteps(null);
            });
            lines.Add(line);
            PositionSteps(line);
        }
        void MoveLine(StepLine line,int delta)
        {
            int i=lines.IndexOf(line)+delta;
            if(i<0||i>=lines.Count)return;
            lines.Remove(line);
            lines.Insert(i,line);
            PositionSteps(line);
        }
        void PositionSteps(StepLine focus)
        {
            rows.SuspendLayout();
            rows.AutoScrollPosition=Point.Empty;
            int tab=0;
            for(int i=0;i<lines.Count;i++){
                var line=lines[i];
                line.Index.Text=(i+1).ToString("00");
                line.Key.AccessibleName=(i+1)+"번 동작 키";
                line.Wait.AccessibleName=(i+1)+"번 대기";
                foreach(var c in line.Controls){c.Top=Px(2+i*33);c.TabIndex=tab++;}
                line.Up.Enabled=i>0;
                line.Down.Enabled=i+1<lines.Count;
            }
            add.Enabled=lines.Count<32;
            rows.ResumeLayout(true);
            if(focus!=null)rows.ScrollControlIntoView(focus.Key);
        }
        internal KeySequence ReadSequence()
        {
            if(trigger.Value==Keys.None)throw new InvalidDataException("연속 입력을 시작할 실행 키를 지정하세요.");
            var s=new KeySequence{Slot=slot,Trigger=trigger.Value};
            foreach(var l in lines){
                if(l.Key.Value!=Keys.None)s.Steps.Add(new SequenceStep{Key=l.Key.Value,WaitMs=l.Wait.Milliseconds});
            }
            if(s.Steps.Count==0)throw new InvalidDataException("동작 키를 하나 이상 지정하세요.");
            return s;
        }
        void Commit(object sender,EventArgs args)
        {
            try {Result=ReadSequence();DialogResult=DialogResult.OK;}
            catch(InvalidDataException e){message.ForeColor=Amber;message.Text=e.Message;}
        }
    }
}

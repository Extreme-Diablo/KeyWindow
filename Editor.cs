using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using CheckBoxState=System.Windows.Forms.VisualStyles.CheckBoxState;

namespace KeyWindow
{
    // The first click arms the field. Only a subsequent click inside it can bind a button.
    internal sealed class KeyField : Control
    {
        Keys value;
        bool armed,hover;
        internal bool Armed { get { return armed; } }
        ToolTip helpTip;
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
            // Keep X1/X2 in the field instead of passing them to native navigation.
            SetStyle(ControlStyles.Selectable|ControlStyles.UserMouse|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint,true);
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
            const string hint="칸을 왼쪽 클릭한 뒤 키를 누르거나 같은 칸에서 마우스 버튼을 누르세요.\n‘키 입력’ 표시가 없을 때는 × 또는 우클릭으로 지웁니다.";
            helpTip.SetToolTip(this,value==Keys.None ? hint : Profile.FullKeyName(value)+"  ·  "+hint);
        }
        const int ClearWidth=20;
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear((armed ? Surface.Armed : hover ? Surface.Hover : Surface.Edge).Value);
            string s=armed ? "키 입력" : Text;
            bool clear=Enabled && !armed && value!=Keys.None;
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;
            TextRenderer.DrawText(e.Graphics,s,Font,new Rectangle(3,0,Width-(clear ? ClearWidth+3 : 6),Height),
                (Enabled ? Surface.Ink : Surface.Subdued).Value,flags);
            if(clear)
                TextRenderer.DrawText(e.Graphics,"×",Font,new Rectangle(Width-ClearWidth,0,ClearWidth,Height),
                    Surface.Muted.Value,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            if(Focused)ControlPaint.DrawBorder(e.Graphics,ClientRectangle,Surface.Accent.Value,ButtonBorderStyle.Solid);
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(!Enabled || !ClientRectangle.Contains(e.Location))return;
            Focus();
            if(armed){
                switch(e.Button){
                    case MouseButtons.Left: Record(Keys.LButton); break;
                    case MouseButtons.Right: Record(Keys.RButton); break;
                    case MouseButtons.Middle: Record(Keys.MButton); break;
                    case MouseButtons.XButton1: Record(Keys.XButton1); break;
                    case MouseButtons.XButton2: Record(Keys.XButton2); break;
                }
                return;
            }
            if(e.Button==MouseButtons.Right || (e.Button==MouseButtons.Left && value!=Keys.None && e.X>=Width-ClearWidth)){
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
            Record(key);
            return true;
        }
        void Record(Keys key)
        {
            if(Profile.IsSupported(key)){
                armed=false;
                if(key==Value || AcceptKey==null || AcceptKey(key))Value=key;
                Invalidate();
            }else System.Media.SystemSounds.Beep.Play();
        }
    }

    internal sealed class TimeField : TextBox,IThemed
    {
        internal TimeField(Control parent,string name,int x,int y,int width)
        {
            AccessibleName=name;
            Font=Surface.FontAt(14,false);
            ApplyTheme();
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
            ApplyTheme();
            TabStop=!ReadOnly;
        }
        public void ApplyTheme()
        {
            BackColor=(ReadOnly ? Surface.Inactive : Surface.Edge).Value;
            ForeColor=(ReadOnly ? Surface.Subdued : Surface.Ink).Value;
        }
        protected override void OnEnabledChanged(EventArgs e)
        {
            // A disabled native edit box forces gray text even on a dark background.
            SetStyle(ControlStyles.UserPaint,!Enabled);
            base.OnEnabledChanged(e);
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Enabled){base.OnPaint(e);return;}
            e.Graphics.Clear(Surface.Inactive.Value);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Surface.Subdued.Value,
                TextFormatFlags.Right|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        }
    }

    internal sealed class OptionCheck : CheckBox
    {
        internal OptionCheck()
        {
            Font=Surface.FontAt(13,false);
            DoubleBuffered=true;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            // ButtonBase can reuse the old frame. Clear it and use the same layout
            // in both states so changing styles or starting a run never doubles the text.
            e.Graphics.Clear(BackColor);
            bool hot=Enabled && Visible && ClientRectangle.Contains(PointToClient(MousePosition));
            bool down=hot && Capture && (MouseButtons&MouseButtons.Left)!=0;
            var state=Checked
                ? !Enabled ? CheckBoxState.CheckedDisabled : down ? CheckBoxState.CheckedPressed :
                    hot ? CheckBoxState.CheckedHot : CheckBoxState.CheckedNormal
                : !Enabled ? CheckBoxState.UncheckedDisabled : down ? CheckBoxState.UncheckedPressed :
                    hot ? CheckBoxState.UncheckedHot : CheckBoxState.UncheckedNormal;
            var glyph=CheckBoxRenderer.GetGlyphSize(e.Graphics,state);
            int top=(Height-glyph.Height)/2;
            CheckBoxRenderer.DrawCheckBox(e.Graphics,new Point(0,top),state);
            int offset=glyph.Width+5;
            var bounds=new Rectangle(offset,0,Width-offset,Height);
            var ink=(Enabled ? Surface.Ink : Surface.Subdued).Value;
            TextRenderer.DrawText(e.Graphics,Text,Font,bounds,ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,bounds,ink,BackColor);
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
            using(var pen=new Pen(Surface.Border.Value))e.Graphics.DrawRectangle(pen,0,10,Width-1,Height-11);
            TextRenderer.DrawText(e.Graphics," "+title+" ",Font,new Point(7,0),Surface.Ink.Value,BackColor,TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class Choice : ComboBox,IThemed
    {
        internal Choice(Control parent,string name,int x,int y,int w,params string[] items)
        {
            AccessibleName=name;
            Bounds=Surface.Box(x,y,w,25);
            DrawMode=DrawMode.OwnerDrawFixed;
            ItemHeight=Surface.Px(19);
            DropDownStyle=ComboBoxStyle.DropDownList;
            ApplyTheme();
            FlatStyle=FlatStyle.Flat;
            Items.AddRange(items);
            SelectedIndex=0;
            parent.Controls.Add(this);
        }
        public void ApplyTheme()
        {
            BackColor=Surface.Input.Value;
            ForeColor=Surface.Ink.Value;
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if(e.Index<0)return;
            bool selected=(e.State&DrawItemState.Selected)!=0;
            using(var b=new SolidBrush(selected ? Surface.Selected.Value : BackColor))
                e.Graphics.FillRectangle(b,e.Bounds);
            Color ink=selected ? Surface.OnColor.Value : Enabled ? ForeColor : Surface.Subdued.Value;
            TextRenderer.DrawText(e.Graphics,Items[e.Index].ToString(),Font,e.Bounds,ink,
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
                Color border=(Focused ? Surface.Accent : Surface.Border).Value;
                using(var p=new Pen(border)){
                    g.DrawRectangle(p,0,0,Width-1,Height-1);
                    g.DrawLine(p,Width-23,0,Width-23,Height-1);
                }
                int mid=Height/2;
                Color ink=(Enabled ? Surface.Ink : Surface.Subdued).Value;
                using(var p=new Pen(ink))
                    g.DrawLines(p,new[]{new Point(Width-16,mid-2),new Point(Width-12,mid+2),new Point(Width-8,mid-2)});
                TextRenderer.DrawText(g,Text,Font,new Rectangle(3,0,Width-25,Height),ink,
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
        const string InputHint="칸을 왼쪽 클릭한 뒤 같은 칸에서\n키나 마우스 버튼을 누르세요.";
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
        readonly CaptionLabel message;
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
            message.SetTone(other==null ? Muted : Amber);
            message.Text=other==null ? InputHint :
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
            rows=new Panel{Bounds=Box(12,84,436,267),AutoScroll=true};
            Controls.Add(rows);
            add=ActionButton(this,"+  단계 추가",16,360,132,32,delegate { AddLine(Keys.None,0); });
            Caption(this,"최대 32단계  ·  마지막 대기 후 처음부터 반복",156,358,292,36,Muted,12);
            message=Caption(this,InputHint,16,401,220,49,Muted,13);
            message.TextChanged+=delegate {tip.SetToolTip(message,message.Text);};
            ActionButton(this,"확인",250,407,94,38,Commit).SetColors(Primary,OnColor);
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
            catch(InvalidDataException e){message.SetTone(Amber);message.Text=e.Message;}
        }
    }
}

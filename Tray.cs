using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace KeyWindow
{
    // A tray editor opened while the helper is minimized has no visible owner.
    // It can take keyboard focus once the user clicks a field.
    internal abstract class TrayEditor : Surface
    {
        protected override bool ShowWithoutActivation { get { return !Modal; } }
        protected void Finish(DialogResult result)
        {
            DialogResult=result;
            if(Visible && !Modal)Close();
        }
    }

    internal sealed class AboutForm : Surface
    {
        const string Email="extreame.diablo@proton.me";
        static readonly Icon Logo=AppIcon==null ? null : new Icon(AppIcon,48,48);
        protected override bool ShowWithoutActivation { get { return true; } }

        internal AboutForm(Action<string> open)
        {
            Text="KeyWindow 정보";
            ShowInTaskbar=true;
            MinimizeBox=false;
            FitScreen(464,232);
            PositionNearTray();

            Caption(this,"KeyWindow",88,15,192,34,Ink,24,true);
            Caption(this,"버전 "+Application.ProductVersion,280,19,162,28,Accent,15,true)
                .TextAlign=ContentAlignment.MiddleRight;
            Caption(this,"디아블로 IV용 Windows 키보드·마우스 입력 헬퍼",88,49,356,25,Muted);
            Caption(this,"프로젝트",20,98,92,30,Muted);
            AddLink(98,GitHubRelease.ProjectAddress,delegate{open("https://"+GitHubRelease.ProjectAddress);});
            Caption(this,"문의 이메일",20,133,92,30,Muted);
            AddLink(133,Email,delegate{open("mailto:"+Email);});
            Caption(this,BuildVersion.Copyright,20,183,330,32,Muted,13);
            CancelButton=ActionButton(this,"닫기",360,183,84,32,delegate{Close();});
        }
        void AddLink(int y,string text,Action open)
        {
            var link=new AboutLink{Text=text,Bounds=Box(116,y,328,30),AutoSize=false,
                TextAlign=ContentAlignment.MiddleLeft,LinkBehavior=LinkBehavior.HoverUnderline,
                UseMnemonic=false,TabStop=true};
            link.LinkClicked+=delegate{open();};
            link.ApplyTheme();
            Controls.Add(link);
        }
        sealed class AboutLink : LinkLabel,IThemed
        {
            public void ApplyTheme()
            {
                LinkColor=VisitedLinkColor=Accent.Value;
                ActiveLinkColor=Ink.Value;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if(Logo!=null)e.Graphics.DrawIconUnstretched(Logo,Box(20,20,54,54));
            using(var line=new Pen(Edge.Value)){
                e.Graphics.DrawLine(line,Px(20),Px(86),Px(444),Px(86));
                e.Graphics.DrawLine(line,Px(20),Px(172),Px(444),Px(172));
            }
        }
    }

    internal sealed partial class MainForm
    {
        NotifyIcon trayIcon;
        Icon unboundIcon;
        ContextMenuStrip trayMenu;
        ToolStripMenuItem trayTitle,trayStatus,pauseItem,stopItem,recoverItem,scheduleItem,cancelItem,filesItem;
        ToolStripMenuItem updateItem,hudItem,resumeRegularItem;
        readonly StopSchedule schedule=new StopSchedule();
        // A return belongs to one binding, never to a title or a future game.
        Target scheduledGame;
        Target BoundGame { get { return target!=null && target.IsGame && !target.Demo ? target : null; } }
        bool ReturnScheduled { get { return scheduledGame!=null && scheduledGame==target && returnKey!=Keys.None; } }
        int pendingMinutes;
        long? startedAt;
        long nextMenuRefresh;
        bool trayPaused;
        TrayEditor scheduleEditor;
        AboutForm about;
        bool choosingTime { get { return scheduleEditor!=null; } }
        internal event Action<string,string> ProblemReported;

        internal void EnableTray()
        {
            try{
                BuildTrayMenu();
                unboundIcon=StatusIcon(false,true);
                trayIcon=new NotifyIcon{ContextMenuStrip=trayMenu};
                trayIcon.MouseDoubleClick+=delegate(object sender,MouseEventArgs e){
                    if(e.Button==MouseButtons.Left)ShowHelper();
                };
                trayIcon.BalloonTipClicked+=delegate{ShowHelper();};
                UpdateTray();
                trayIcon.Visible=true;
            }catch(Exception e){
                activity.Write("트레이 오류",e.Message);
                DisposeTray();
            }
        }
        void ShowHelper()
        {
            if(!Enabled || Disposing || IsDisposed)return;
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            if(!Visible)Show();
            Activate();
        }
        void OpenAbout()
        {
            if(busy || !Enabled || Disposing || IsDisposed)return;
            if(about!=null && !about.IsDisposed){
                about.RaiseWithoutActivation();
                return;
            }
            about=new AboutForm(OpenAboutLink);
            about.FormClosed+=delegate{about=null;};
            about.Show();
        }
        async void OpenAboutLink(string address)
        {
            try{await Task.Run(()=>LaunchLink(address));}
            catch(Exception e){
                activity.Write("프로그램 정보","링크 열기 실패 · "+e.Message);
                NotifyProblem("링크 열기 실패","기본 브라우저 또는 메일 앱 설정을 확인하세요.");
            }
        }
        void DisposeTray()
        {
            if(about!=null){about.Dispose();about=null;}
            if(trayPreview!=null){trayPreview.Dispose();trayPreview=null;}
            if(hudEditor!=null){hudEditor.Dispose();hudEditor=null;}
            if(scheduleEditor!=null){scheduleEditor.Dispose();scheduleEditor=null;}
            if(diagnostics!=null){diagnostics.Dispose();diagnostics=null;}
            if(trayIcon!=null){
                trayIcon.Visible=false;
                trayIcon.Dispose();
                trayIcon=null;
            }
            if(trayMenu!=null){trayMenu.Dispose();trayMenu=null;}
            if(unboundIcon!=null){unboundIcon.Dispose();unboundIcon=null;}
        }
        internal override void RefreshTheme()
        {
            base.RefreshTheme();
            if(receiver!=null && !receiver.IsDisposed)receiver.RefreshTheme();
            if(diagnostics!=null)diagnostics.RefreshTheme();
            if(about!=null)about.RefreshTheme();
            if(hudEditor!=null)hudEditor.RefreshTheme();
            if(trayPreview!=null && trayPreview.Window!=null)trayPreview.Window.RefreshTheme();
            if(hudEditor!=null && hudEditor.Preview!=trayPreview && hudEditor.Preview.Window!=null)
                hudEditor.Preview.Window.RefreshTheme();
            if(scheduleEditor!=null && !scheduleEditor.Modal)scheduleEditor.RefreshTheme();
            if(updateResult==null)return;
            try{updateResult.RefreshTheme();}
            catch(Exception e){UpdateFailure("결과창 스타일 변경",e);}
        }
        void NotifyProblem(string title,string message)
        {
            if(Disposing || IsDisposed)return;
            try{
                if(ProblemReported!=null)ProblemReported(title,message);
                if(trayIcon!=null && trayIcon.Visible)
                    trayIcon.ShowBalloonTip(6000,"KeyWindow · "+title,message,ToolTipIcon.Warning);
            }catch(Exception e){activity.Write("알림 오류",e.Message);}
        }
        void BuildTrayMenu()
        {
            trayMenu=new ContextMenuStrip{ShowImageMargin=false,Renderer=new RecentMenuRenderer(),Font=Font};
            trayTitle=new ToolStripMenuItem{Enabled=false,Tag=Ink};
            trayStatus=new ToolStripMenuItem{Enabled=false};
            trayMenu.Items.Add(trayTitle);
            trayMenu.Items.Add(trayStatus);
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("헬퍼 열기",null,delegate{ShowHelper();});
            trayMenu.Items.Add(new ToolStripMenuItem("실행 상태 진단",null,delegate{OpenDiagnostics();}){
                ShortcutKeyDisplayString="Ctrl+D"
            });
            trayMenu.Items.Add("화면 인식 테스트",null,delegate{OpenHudPreview();});
            hudItem=new ToolStripMenuItem("화면 인식 설정…",null,delegate{EditHudSettings();});
            trayMenu.Items.Add(hudItem);
            pauseItem=new ToolStripMenuItem("일시정지",null,delegate{ToggleTrayPause(clock.ElapsedMilliseconds);});
            resumeRegularItem=new ToolStripMenuItem("일반 동작 재개",null,delegate{
                if(!Active || trayPaused || !engine.RegularResumeRequired || busy || CheckScheduledStop(clock.ElapsedMilliseconds))return;
                engine.ResumeRegular();
                activity.Write("트레이","일반 동작 재개 요청");
                UpdateView();
            }){Visible=false};
            stopItem=new ToolStripMenuItem("중지",null,delegate{
                if(!Active && !Returning)return;
                Stop("트레이에서 중지했습니다.","트레이 중지");
                ResetSample();
            });
            recoverItem=new ToolStripMenuItem("게임 창 복구",null,delegate{RecoverFromTray();});
            trayMenu.Items.Add(resumeRegularItem);
            trayMenu.Items.Add(pauseItem);
            trayMenu.Items.Add(stopItem);
            trayMenu.Items.Add(recoverItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            scheduleItem=new ToolStripMenuItem("예약 중지");
            scheduleItem.DropDown=new ToolStripDropDownMenu{ShowImageMargin=false,Renderer=trayMenu.Renderer};
            foreach(int minutes in new[]{15,30,60,120}){
                string text=minutes<60 ? minutes+"분 후" : minutes/60+"시간 후";
                scheduleItem.DropDownItems.Add(text,null,delegate{ScheduleAfter(minutes,clock.ElapsedMilliseconds);});
            }
            scheduleItem.DropDownItems.Add("시각 지정…",null,delegate{ChooseStopTime();});
            AddReturnKeyMenu();
            scheduleItem.DropDownItems.Add(new ToolStripSeparator());
            cancelItem=new ToolStripMenuItem("예약 취소",null,delegate{CancelSchedule();});
            scheduleItem.DropDownItems.Add(cancelItem);
            trayMenu.Items.Add(scheduleItem);
            filesItem=new ToolStripMenuItem("최근 파일");
            filesItem.DropDown=new ToolStripDropDownMenu{ShowImageMargin=false,Renderer=trayMenu.Renderer};
            trayMenu.Items.Add(filesItem);
            trayMenu.Items.Add(new ToolStripSeparator());
            updateItem=new ToolStripMenuItem("업데이트 확인",null,delegate{
                if(!Enabled)return;
                CheckForUpdates(true);
            });
            trayMenu.Items.Add(updateItem);
            trayMenu.Items.Add("프로그램 정보",null,delegate{OpenAbout();});
            trayMenu.Items.Add("종료",null,delegate{if(!busy && Enabled)Close();});
            trayMenu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
                if(busy || !Enabled || Disposing || IsDisposed){e.Cancel=true;return;}
                FillRecentMenu(filesItem.DropDown);
                RefreshTrayMenu(clock.ElapsedMilliseconds);
            };
        }
        string TrayState()
        {
            if(Returning)return "귀환 키 전송 중";
            if(CheckingReturn)return "마을 화면 확인 중";
            if(!valid)return "설정 확인";
            if(!Active)return target==null ? "대상 미지정" : target.Demo ? "테스트 준비" : "준비";
            if(trayPaused)return "전체 일시정지";
            if(ProtectingReturn)return "귀환 보호 중";
            if(engine.WaitingForWindow)return engine.WaitStatus;
            if(engine.FocusPaused)return "게임 복귀 대기";
            if(engine.RegularBlock!=null)return engine.SequenceCount==0 ? engine.RegularBlock :
                "연속 실행 중 · "+engine.RegularBlock;
            return state.Text;
        }
        string ScheduleText(long now)
        {
            return pendingMinutes>0 ? "시작 후 "+pendingMinutes+"분" : schedule.Describe(now,DateTime.Now);
        }
        void RefreshTrayMenu(long now)
        {
            nextMenuRefresh=now+1000;
            trayMenu.BackColor=scheduleItem.DropDown.BackColor=Block.Value;
            trayMenu.ForeColor=scheduleItem.DropDown.ForeColor=Ink.Value;
            string name=Text.Length>35 ? Text.Substring(0,34)+"…" : Text;
            trayTitle.Text="KeyWindow "+Application.ProductVersion+"   ·   "+name.Replace("&","&&");
            trayTitle.ToolTipText=Text;
            string status=TrayState();
            if(Active && startedAt.HasValue){
                long seconds=Math.Max(0,now-startedAt.Value)/1000;
                status+=string.Format("   ·   {0:00}:{1:00}:{2:00}",seconds/3600,seconds/60%60,seconds%60);
            }
            trayStatus.Text=status;
            trayStatus.Tag=!Active ? Muted : paused ? Amber : Accent;
            pauseItem.Text=trayPaused ? "재개" : "전체 일시정지";
            resumeRegularItem.Visible=Active && !trayPaused && engine.RegularResumeRequired;
            pauseItem.Enabled=Active;
            stopItem.Enabled=Active || Returning;
            stopItem.Text=Returning ? "귀환 취소" : "중지";
            recoverItem.Enabled=target!=null && target.IsGame && !target.Demo && (parking.Parked || target.Minimized);
            cancelItem.Enabled=schedule.Armed || pendingMinutes!=0;
            scheduleItem.Text=(!Active && ReturnScheduled ? "예약 귀환" : "예약 중지")+
                (cancelItem.Enabled ? "   ·   "+ScheduleText(now) : "");
            RefreshReturnKeyMenu();
            filesItem.Enabled=!Active && !busy && !Returning;
            updateItem.Text=updateQuery!=null ? "업데이트 확인 중…" : pendingUpdate!=null ? "업데이트 확인 결과" : "업데이트 확인";
            updateItem.Enabled=!busy && updateQuery==null;
            scheduleItem.Enabled=!Returning && !choosingTime;
            hudItem.Enabled=!Returning && !CheckingReturn;
        }
        void UpdateTray()
        {
            if(trayMenu==null)return;
            try{
                if(trayMenu.Visible)RefreshTrayMenu(clock.ElapsedMilliseconds);
                if(trayIcon==null)return;
                Icon next=Active ? (paused ? pausedIcon : runningIcon) : target==null ? unboundIcon : AppIcon;
                next=next ?? AppIcon ?? SystemIcons.Application;
                if(trayIcon.Icon!=next)trayIcon.Icon=next;
                string text="KeyWindow · "+TrayState()+
                    (!Active && ReturnScheduled ? " · 예약 귀환" : pendingMinutes>0 || schedule.Armed ? " · 예약 중지" : "")+" · "+Text;
                if(text.Length>63)text=text.Substring(0,62)+"…";
                if(trayIcon.Text!=text)trayIcon.Text=text;
            }catch(Exception e){activity.Write("트레이 오류",e.Message);}
        }
        void ToggleTrayPause(long now)
        {
            if(!Active || busy || CheckScheduledStop(now))return;
            try{
                trayPaused=!trayPaused;
                if(trayPaused){
                    engine.Tick(now,false,false,true);
                    if(!engine.RecoveryPending && aim!=null && !parking.Parked){
                        aim.Restore();
                        aim.ResetAfterMinimize();
                    }
                    paused=true;
                    activity.Write("일시정지","트레이 전체 일시정지");
                }else{
                    // A focus round-trip while paused can invalidate both the game's
                    // held-key state and the last delivered point.
                    if(!engine.RecoveryPending){
                        engine.WindowRestored("트레이 일시정지 해제");
                        if(aim!=null && !parking.Parked)aim.ResetAfterMinimize();
                    }
                    activity.Write("트레이","전체 일시정지 해제");
                }
                // Apply focus and physical pause-key conditions on the next input tick.
                UpdateView();
            }catch(Exception e){Fail(e);UpdateView();}
        }
        void RecoverFromTray()
        {
            if(busy || target==null || !target.IsGame || target.Demo || !target.StillOwned)return;
            try{
                // The window may already have been restored since the menu opened.
                // A restore-only command must never accidentally minimize it.
                if(target.Minimized)parking.ObserveMinimize(target);
                if(parking.Parked){
                    keepVisible=true;
                    parkingError=null;
                    RestoreGame("트레이",true);
                }
            }catch(Exception e){Fail(e);}
            UpdateView();
        }
        void ScheduleAfter(int minutes,long now)
        {
            schedule.Cancel();
            scheduledGame=BoundGame;
            pendingMinutes=minutes;
            StartCountdown(now);
            activity.Write("예약 중지",ScheduleText(now));
            UpdateMeter();
            UpdateTray();
        }
        void StartCountdown(long now)
        {
            if(pendingMinutes==0 || (!Active && !ReturnScheduled))return;
            schedule.After(now,pendingMinutes);
            pendingMinutes=0;
        }
        void ScheduleAt(DateTime now,TimeSpan selectedTime)
        {
            pendingMinutes=0;
            scheduledGame=BoundGame;
            schedule.At(now,selectedTime);
            activity.Write("예약 중지",ScheduleText(clock.ElapsedMilliseconds));
            UpdateMeter();
            UpdateTray();
        }
        void ChooseStopTime()
        {
            EditSchedule(()=>new StopTimeDialog(DateTime.Now),dialog=>ScheduleAt(DateTime.Now,dialog.SelectedTime));
        }
        void EditSchedule<T>(Func<T> create,Action<T> apply) where T:TrayEditor
        {
            if(Returning || busy || choosingTime || !Enabled || Disposing || IsDisposed)return;
            var dialog=create();
            scheduleEditor=dialog;
            if(WindowState!=FormWindowState.Minimized){
                try{
                    using(dialog)if(dialog.ShowDialog(this)==DialogResult.OK)apply(dialog);
                }finally{scheduleEditor=null;}
                return;
            }
            try{
                dialog.PositionNearTray();
                dialog.FormClosed+=delegate{
                    scheduleEditor=null;
                    if(!Disposing && !IsDisposed && dialog.DialogResult==DialogResult.OK)apply(dialog);
                };
                dialog.Show();
            }catch{
                scheduleEditor=null;
                dialog.Dispose();
                throw;
            }
        }
        void CancelSchedule()
        {
            ClearSchedule("예약 취소");
            UpdateMeter();
            UpdateTray();
        }
        void ClearSchedule(string reason=null)
        {
            if(reason!=null && (schedule.Armed || pendingMinutes>0))activity.Write("예약 중지",reason);
            scheduledGame=null;
            pendingMinutes=0;
            schedule.Cancel();
        }
        void UnbindSchedule(string reason)
        {
            if(scheduledGame!=null || target!=null)ClearSchedule(reason+" · 예약 취소");
        }
        void RunStarted(long now)
        {
            CancelReturnCheck();
            startedAt=now;
            if(scheduledGame==null && (pendingMinutes>0 || schedule.Armed))scheduledGame=BoundGame;
            if(pendingMinutes>0){
                StartCountdown(now);
                activity.Write("예약 중지",ScheduleText(now));
            }
        }
        void RunEnded()
        {
            trayPaused=false;
            manualReturn=null;
            ResetPauseKeys();
            if(!startedAt.HasValue)return;
            startedAt=null;
            if(ReturnScheduled)activity.Write("예약 중지","입력 중지 · 예약 귀환 유지 · "+ScheduleText(clock.ElapsedMilliseconds));
            else ClearSchedule("실행 종료로 예약 취소 · 귀환 생략");
        }
        bool CheckScheduledStop(long now)
        {
            if(!schedule.Armed || !schedule.Due(now,DateTime.Now))return false;
            bool changed=scheduledGame!=null && scheduledGame!=target;
            if(changed || (!Active && !ReturnScheduled)){
                ClearSchedule(changed ? "대상 창 변경 · 예약 취소" : "실행 대기 중 예약 만료");
                UpdateTray();
                return false;
            }
            ClearSchedule();
            StopAndReturn(now);
            ResetSample();
            return true;
        }
    }
}

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed partial class MainForm
    {
        DiagnosticsForm diagnostics;
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        // Retain only the last event of each kind for this instance, even with the panel closed.
        string lastStop,lastInputError,lastRecovery;
        static string DiagnosticEvent(string detail)
        {
            return DateTime.Now.ToString("MM.dd HH:mm:ss")+"  ·  "+detail;
        }
        void RecordStop(string reason){lastStop=DiagnosticEvent(reason);}
        void RecordInputError(string reason){lastInputError=DiagnosticEvent(reason);}
        void RecordRecovery(string detail){lastRecovery=DiagnosticEvent(detail);}

        void OpenDiagnostics()
        {
            if(busy || !Enabled || Disposing || IsDisposed)return;
            bool detached=WindowState==FormWindowState.Minimized;
            // Windows hides owned windows on minimize. Reopen a hidden panel
            // independently instead of restoring its owner.
            if(detached && diagnostics!=null && diagnostics.Owner!=null){
                diagnostics.Dispose();
                diagnostics=null;
            }
            if(diagnostics==null || diagnostics.IsDisposed){
                diagnostics=new DiagnosticsForm(this,UpdateDiagnostics);
                diagnostics.FormClosed+=delegate{diagnostics=null;};
                if(detached)diagnostics.Show();
                else diagnostics.Show(this);
            }else{
                UpdateDiagnostics(diagnostics);
                if(detached)SetWindowPos(diagnostics.Handle,IntPtr.Zero,0,0,0,0,0x213); // Raise without activation.
                else diagnostics.Activate();
            }
            // Log one snapshot on request, not the periodic refresh.
            if(diagnostics!=null)activity.Write("실행 상태 진단",diagnostics.Status.Text+" · "+diagnostics.WindowName.Text+
                " · "+diagnostics.Response.Text+" · "+diagnostics.Aim.Text+" · "+diagnostics.Schedule.Text);
        }
        void UpdateDiagnostics(DiagnosticsForm view)
        {
            if(Disposing || IsDisposed)return;
            string status=valid ? TrayState() : "설정 확인";
            if(Active && !paused && !engine.SequenceOnly && engine.SequenceCount>0)status="일반 키와 연속 키 실행 중";
            view.Status.Text=status;
            view.Status.SetTone(paused || !valid ? Amber : Active ? Accent : Ink);
            view.ProfileName.Text=Text;

            // Observe the existing window only. No probes or input messages are sent.
            bool connected=target!=null && target.StillOwned;
            bool hung=connected && target.Hung;
            string mode=!connected ? "" : target.Minimized ? "실제 최소화" :
                parking.Parked ? parking.Method : target.Hidden ? "숨김" : target.Foreground ? "활성" : "비활성";
            if(connected && Active && target.IsGame)mode=DisplayName+"  ·  "+mode;
            view.WindowName.Text=target==null ? "대상 미지정" :
                !connected ? "대상 창 연결 끊김" : target.Name+"  ·  "+mode;
            view.Response.Text=!connected ? "확인할 창 없음" : target.Demo ? "테스트 창 연결됨" :
                hung ? "응답 없음 (Windows 기준)" : "응답 지연 감지 안 됨 (Windows 기준)";
            view.Response.SetTone(hung || (target!=null && !connected) ? Amber : Ink);
            view.Aim.Text=AimDescription(connected);
            view.Schedule.Text=ScheduleText(clock.ElapsedMilliseconds);
            if(schedule.Armed || pendingMinutes>0)
                view.Schedule.Text+=returnKey==Keys.None ? "  ·  귀환 끄기" : "  ·  귀환 키 "+KeyName(returnKey);
            view.Error.Text=lastInputError ?? "이전 오류 없음";
            view.Error.SetTone(lastInputError==null ? Muted : Amber);
            view.Recovery.Text=lastRecovery ?? "복구 기록 없음";
            view.StopReason.Text=lastStop ?? "중지 기록 없음";
        }
        string AimDescription(bool connected)
        {
            if(!connected || !Active)return "사용 안 함";
            if(target.Demo)return "테스트 창에서는 사용 안 함";
            if(engine.ForegroundOnly)return "직접 조준";
            if(aim==null)return "좌표 미지정";
            string phase=target.Minimized ? "복구 대기" : trayPaused ? "일시정지" :
                engine.WaitingForWindow ? engine.WaitStatus : target.Foreground ? "직접 조준" :
                aim.Delivered ? "전달 완료" : "전달 대기";
            return phase+"  ·  "+aim.Status;
        }
    }

    internal sealed class DiagnosticsForm : Surface
    {
        readonly Timer refresh=new Timer{Interval=1000};
        internal readonly CaptionLabel Status,ProfileName,WindowName,Response,Aim,Schedule,Error,Recovery,StopReason;
        protected override bool ShowWithoutActivation { get { return true; } }

        internal DiagnosticsForm(MainForm owner,Action<DiagnosticsForm> update)
        {
            Text="실행 상태 진단 · KeyWindow "+Application.ProductVersion;
            ShowInTaskbar=false;
            MinimizeBox=false;
            bool detached=owner.WindowState==FormWindowState.Minimized;
            Rectangle work=(detached ? Screen.FromPoint(Cursor.Position) : Screen.FromControl(owner)).WorkingArea;
            FitScreen(580,446,work);
            if(detached)PositionNearTray();
            else{
                StartPosition=FormStartPosition.Manual;
                int x=owner.Right+8;
                if(x+Width>work.Right)x=owner.Left-Width-8;
                if(x<work.Left)x=owner.Left+(owner.Width-Width)/2;
                Location=WindowSession.Fit(new Point(x,owner.Top),Size,work);
            }
            Status=Caption(this,"",18,10,322,34,Ink,17,true);
            ProfileName=Caption(this,"",342,10,220,34,Muted);
            ProfileName.TextAlign=ContentAlignment.MiddleRight;
            var live=new Frame(this,"현재 상태",14,48,552,150);
            WindowName=Row(live,"대상 창",24,28);
            Response=Row(live,"창 응답",53,28);
            Aim=Row(live,"조준 좌표",82,28);
            Schedule=Row(live,"예약 중지",111,28);
            var events=new Frame(this,"헬퍼 실행 이후 기록",14,207,552,174);
            Error=Row(events,"최근 입력 오류",20,48);
            Recovery=Row(events,"최근 복구",69,48);
            StopReason=Row(events,"마지막 중지",118,48);
            Caption(this,"Windows와 헬퍼의 상태만 표시합니다.\r\n게임 내 실제 스킬 시전 여부는 확인할 수 없습니다.",18,388,435,48,Muted,13);
            CancelButton=ActionButton(this,"닫기",478,394,88,36,delegate{Close();});
            refresh.Tick+=delegate{update(this);};
            VisibleChanged+=delegate{
                if(Disposing || IsDisposed)return;
                refresh.Enabled=Visible;
                if(Visible)update(this);
            };
        }
        static CaptionLabel Row(Control parent,string title,int y,int height)
        {
            Caption(parent,title,13,y,111,height,Muted,13);
            var value=Caption(parent,"",126,y,412,height,Ink,14);
            value.AccessibleName=title;
            return value;
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)refresh.Dispose();
            base.Dispose(disposing);
        }
    }
}

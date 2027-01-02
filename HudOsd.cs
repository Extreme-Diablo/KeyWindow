using System;

namespace KeyWindow
{
    internal sealed partial class MainForm
    {
        HudOverlay osd;
        IHudMonitor idleHud;
        Target idleGame;
        HudSettings idleSettings;
        bool osdLocked;
        long nextOsd;

        void ReleaseIdleHud()
        {
            if(idleHud!=null)idleHud.Dispose();
            idleHud=null;
            idleGame=null;
            idleSettings=null;
        }

        void CloseOsd()
        {
            ReleaseIdleHud();
            if(osd!=null)osd.Dispose();
            osd=null;
            nextOsd=0;
        }

        // Read the current frame without changing the run's confirmation count,
        // grace period or key routing. Only an idle, foreground game needs a reader.
        string OsdText()
        {
            string preview=hudEditor!=null ? hudEditor.PreviewStatus : trayPreview!=null ? trayPreview.CurrentStatus : null;
            if(Active || Returning || CheckingReturn || preview!=null)ReleaseIdleHud();
            if(Returning)return "예약 중지  ·  귀환 키 전송 중";
            if(CheckingReturn){
                string latest=returnCheck.Monitor==null ? null : returnCheck.Monitor.CurrentStatus;
                return (latest==null ? "" : latest+"  ·  ")+"예약 귀환 확인 중";
            }
            if(Active){
                if(trayPaused)return "전체 일시정지  ·  트레이에서 재개";
                if(ProtectingReturn)return "귀환 보호 중  ·  일시정지";
                if(engine.WaitingForWindow)return engine.WaitStatus+"  ·  일시정지";
                string status=engine.CurrentHudStatus ?? engine.HudBlock ?? "화면 확인 중";
                string mode=aim!=null && aim.Waiting && !engine.ForegroundOnly ? "조준 대기" :
                    paused || engine.FocusPaused ? "일시정지" :
                    engine.SequenceCount>0 && (engine.SequenceOnly || engine.RegularBlock!=null) ? "연속 입력 중" :
                    engine.RegularBlock!=null ? "일시정지" : "입력 중";
                return status+"  ·  "+mode;
            }
            if(preview!=null)return preview+"  ·  인식 테스트";
            if(idleHud==null || idleGame!=target || idleSettings!=hudSettings){
                ReleaseIdleHud();
                idleHud=OpenHud(target.Window,target.Pid);
                idleGame=target;
                idleSettings=hudSettings;
            }
            return idleHud.CurrentStatus+"  ·  입력 중지";
        }

        void TickOsd(long now)
        {
            if(!hudSettings.Enabled || !hudSettings.ShowOsd || target==null || target.Demo || !target.IsGame){
                if(osd!=null || idleHud!=null)CloseOsd();
                return;
            }
            try{
                // Check focus on every input tick, even when text is throttled.
                if(busy || osdLocked || !target.Foreground || target.Minimized || target.Hidden){
                    ReleaseIdleHud();
                    if(osd!=null)osd.Hide();
                    nextOsd=0;
                    return;
                }
                if(now<nextOsd)return;
                nextOsd=now+100;
                if(!target.Valid || target.Hung){
                    CloseOsd();
                    return;
                }
                if(osd==null)osd=new HudOverlay();
                osd.Update(target,OsdText());
            }catch(Exception error){
                // Display failures must not interrupt the input timer.
                CloseOsd();
                nextOsd=now+3000;
                activity.Write("OSD 오류",error.Message);
            }
        }
    }
}

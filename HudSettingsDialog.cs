using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed class HudSettingsDialog : TrayEditor
    {
        readonly OptionCheck enabled,showOsd,town,mounted,inventory,menu,missing,resume,death,verify;
        readonly TimeField interval,confirmations;
        readonly HudPreview preview;
        readonly CaptionLabel result;
        readonly ActionControl ok;
        bool returning;
        internal HudSettings Settings { get; private set; }
        internal Func<HudSnapshot.InputState> InputStatus { get; set; }
        internal string PreviewStatus { get { return preview.CurrentStatus; } }
        internal HudPreview Preview { get { return preview; } }

        static OptionCheck Option(Control parent,string text,int x,int y,int width,bool value)
        {
            var control=new OptionCheck{Text=text,AccessibleName=text,Bounds=Box(x,y,width,27),Checked=value};
            parent.Controls.Add(control);
            return control;
        }

        internal HudSettingsDialog(HudSettings current,Func<Target> select,HudPreview shared=null)
        {
            Text="화면 인식 설정";
            ShowInTaskbar=true;
            MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;
            FitScreen(464,606);
            Settings=current;
            enabled=Option(this,"화면 인식 사용",18,12,126,current.Enabled);
            showOsd=Option(this,"OSD 표시",146,12,92,current.ShowOsd);
            var side=Caption(this,"가운데 · 왼쪽 HUD 자동 감지",240,12,206,27,Accent,13,true);
            side.TextAlign=System.Drawing.ContentAlignment.MiddleRight;
            Caption(this,"OSD는 활성 게임 왼쪽 위에 화면 판정과 입력 상태를 표시합니다.",18,40,430,22,Muted,13);
            Caption(this,"일반 창이 비활성이거나 최소화되면 화면 확인 없이 입력합니다.",18,62,430,22,Muted,13);

            var conditions=new Frame(this,"활성 게임에서 일반 동작 일시정지",16,90,432,124);
            town=Option(conditions,"마을",16,24,180,current.PauseTown);
            mounted=Option(conditions,"탈것 탑승",220,24,198,current.PauseMounted);
            inventory=Option(conditions,"인벤토리 / 거래창",16,55,192,current.PauseInventory);
            menu=Option(conditions,"지도 / 메뉴",220,55,198,current.PauseMenu);
            missing=Option(conditions,"HUD가 보이지 않을 때 (로딩 등)",16,86,390,current.PauseMissing);

            var actions=new Frame(this,"재개와 알림",16,221,432,147);
            resume=Option(actions,"사냥터 복귀 시 자동 재개",16,23,397,current.AutoResume);
            death=Option(actions,"캐릭터 사망 시 중지 및 알림",16,53,397,current.StopOnDeath);
            verify=Option(actions,"예약 귀환 후 마을 도착 확인",16,83,397,current.VerifyReturn);
            Caption(actions,"귀환 키를 보낸 뒤 최대 20초간 마을 화면 전환을 확인합니다.",16,111,402,25,Muted,12);

            var timing=new Frame(this,"인식 간격",16,374,432,91);
            Caption(timing,"인식 주기",16,23,75,28,Ink,13);
            interval=new TimeField(timing,"인식 주기",95,25,72){MaxLength=4,Milliseconds=current.IntervalMs};
            Caption(timing,"ms",174,23,34,28,Muted,13);
            Caption(timing,"상태 확정 횟수",222,23,98,28,Ink,13);
            confirmations=new TimeField(timing,"상태 확정 횟수",325,25,52){MaxLength=1,Milliseconds=current.Confirmations};
            Caption(timing,"회",385,23,32,28,Muted,13);
            Caption(timing,"일시정지·중지는 연속 확인 후 적용하고 사냥터는 바로 인식합니다.",16,54,406,25,Muted,12);

            ActionButton(this,"인식 테스트",16,478,144,34,delegate{StartPreview();});
            Caption(this,"실시간 게임 화면과 인식 영역을 확인합니다.",172,478,277,34,Ink,13);
            result=Caption(this,"인식 주기 100~1000 ms  ·  확정 횟수 1~5회",18,515,430,41,Muted,13);
            preview=shared ?? new HudPreview(this,select,text=>Message(text,Ink));
            ok=ActionButton(this,"확인",270,559,85,34,Save);
            ok.SetColors(Primary,OnColor);
            AcceptButton=ok;
            CancelButton=ActionButton(this,"취소",362,559,86,34,delegate{Finish(DialogResult.Cancel);});
            EventHandler changed=delegate{
                showOsd.Enabled=conditions.Enabled=actions.Enabled=timing.Enabled=enabled.Checked;
                int ms,count;
                bool valid=!enabled.Checked || ValidTiming(out ms,out count);
                ok.Enabled=valid && !returning;
                Message(!valid ? "인식 주기는 100~1000 ms, 확정 횟수는 1~5회로 입력하세요." :
                    !enabled.Checked ? "자동 인식과 OSD, 귀환 확인이 꺼집니다. 수동 테스트는 가능합니다." :
                    !resume.Checked ? "자동으로 멈춘 뒤 트레이에서 재개를 눌러야 합니다." :
                    "인식 주기 100~1000 ms  ·  확정 횟수 1~5회",valid ? Muted : Amber);
            };
            interval.TextChanged+=changed;
            confirmations.TextChanged+=changed;
            enabled.CheckedChanged+=changed;
            resume.CheckedChanged+=changed;
            changed(this,EventArgs.Empty);
        }

        internal void StartPreview()
        {
            int ms,count;
            if(preview.Window!=null)preview.Window.RaiseWithoutActivation();
            preview.Start(ValidTiming(out ms,out count) ? ms : Settings.IntervalMs);
        }

        // A portal can start while the modeless preview is open. Keep its
        // monitor and confirmation settings intact until the return ends.
        internal void SetReturning(bool value)
        {
            if(returning==value)return;
            returning=value;
            int ms,count;
            ok.Text=value ? "귀환 중" : "확인";
            ok.Enabled=!value && (!enabled.Checked || ValidTiming(out ms,out count));
        }

        void Message(string text,Tone tone)
        {
            result.Text=text;
            result.SetTone(tone);
        }

        bool ValidTiming(out int ms,out int count)
        {
            bool a=int.TryParse(interval.Text,NumberStyles.None,CultureInfo.InvariantCulture,out ms);
            bool b=int.TryParse(confirmations.Text,NumberStyles.None,CultureInfo.InvariantCulture,out count);
            return a && b && ms>=100 && ms<=1000 && count>=1 && count<=5;
        }

        void Save(object sender,EventArgs args)
        {
            if(returning)return;
            int ms,count;
            if(!ValidTiming(out ms,out count)){
                if(enabled.Checked)return;
                ms=Settings.IntervalMs;
                count=Settings.Confirmations;
            }
            Settings=new HudSettings{Enabled=enabled.Checked,ShowOsd=showOsd.Checked,PauseTown=town.Checked,PauseMounted=mounted.Checked,
                PauseMissing=missing.Checked,PauseInventory=inventory.Checked,PauseMenu=menu.Checked,
                AutoResume=resume.Checked,StopOnDeath=death.Checked,VerifyReturn=verify.Checked,
                IntervalMs=ms,Confirmations=count};
            Finish(DialogResult.OK);
        }
    }

    internal sealed partial class MainForm
    {
        HudSettingsDialog hudEditor;
        HudPreview trayPreview;

        void OpenHudPreview()
        {
            if(busy || !Enabled || Disposing || IsDisposed)return;
            if(hudEditor==null && trayPreview==null)trayPreview=new HudPreview(this,()=>target,delegate{});
            var preview=hudEditor!=null ? hudEditor.Preview : trayPreview;
            if(preview.Window!=null){
                preview.Window.RaiseWithoutActivation();
                return;
            }
            if(hudEditor!=null)hudEditor.StartPreview();
            else preview.Start(hudSettings.IntervalMs);
        }

        // Observe the input monitor without consuming a decision or opening
        // another capture. It runs independently from the test preview.
        internal HudSnapshot.InputState PreviewInputStatus()
        {
            var monitor=Active ? engine.HudSource : CheckingReturn ? returnCheck.Monitor : null;
            return new HudSnapshot.InputState{
                foreground=target!=null && target.Foreground, running=Active, paused=Active && paused,
                sequenceOnly=Active && engine.SequenceOnly, status=TrayState(), monitoring=monitor!=null,
                History=monitor!=null ? monitor.Recent() : null,
                block=Active ? engine.RegularBlock : null
            };
        }

        void EditHudSettings()
        {
            if(Returning || CheckingReturn || busy || !Enabled || Disposing || IsDisposed)return;
            if(hudEditor!=null){
                hudEditor.RaiseWithoutActivation();
                return;
            }
            // Independent of the schedule editors and the helper's minimized state.
            var shared=trayPreview!=null && trayPreview.Window!=null ? trayPreview : null;
            var dialog=new HudSettingsDialog(hudSettings,()=>target,shared){InputStatus=PreviewInputStatus};
            hudEditor=dialog;
            try{
                dialog.SetReturning(ProtectingReturn);
                if(WindowState==FormWindowState.Minimized)dialog.PositionNearTray();
                else{
                    var work=Screen.FromControl(this).WorkingArea;
                    int x=Right+8+dialog.Width<=work.Right ? Right+8 : Left-dialog.Width-8;
                    dialog.StartPosition=FormStartPosition.Manual;
                    dialog.Location=WindowSession.Fit(new Point(x,Top),dialog.Size,work);
                }
                dialog.FormClosed+=delegate{
                    hudEditor=null;
                    if(!Disposing && !IsDisposed && dialog.DialogResult==DialogResult.OK)
                        ApplyHudSettings(dialog.Settings);
                    if(!Disposing && !IsDisposed && shared!=null && shared.Window!=null)
                        shared.Start(hudSettings.IntervalMs);
                };
                dialog.Show();
            }catch{
                hudEditor=null;
                dialog.Dispose();
                throw;
            }
        }

        void ApplyHudSettings(HudSettings settings)
        {
            bool restartMonitor=!hudSettings.SameMonitorSettings(settings);
            hudSettings=settings;
            if(Active && restartMonitor)ConfigureHud(engine,target);
            CloseOsd();
            activity.Write("화면 인식 설정",hudSettings.Enabled ?
                hudSettings.IntervalMs+" ms · 연속 "+hudSettings.Confirmations+"회 · OSD "+
                (hudSettings.ShowOsd ? "켜짐" : "꺼짐") : "사용 안 함");
            UpdateView();
        }
    }
}

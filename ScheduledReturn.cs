using System;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed partial class MainForm
    {
        Keys returnKey=Keys.T;
        ToolStripMenuItem returnItem;

        // The player has already sent the key. Suppress skills for the cast,
        // without sending another return or ending the run or its schedule.
        internal const int ReturnTimeoutMs=20000;
        ReturnCheck manualReturn;
        bool ProtectingReturn { get { return manualReturn!=null; } }

        bool IsStopBinding(Keys key)
        {
            return profile.Stops.Exists(stop=>Profile.Overlaps(stop,key));
        }

        void ProtectManualReturn(long now)
        {
            manualReturn=NewReturnCheck(target,engine.LatestHud,now);
            activity.Write("직접 귀환",KeyName(returnKey)+" · 귀환 보호 시작");
        }

        void CheckManualReturn(long now)
        {
            if(!ProtectingReturn)return;
            // Borrow the running engine's monitor. Never open a second capture
            // or close the monitor which will keep enforcing the town setting.
            string result;
            if(now>=manualReturn.Expires)result="마을 화면 미확인 · 확인 시간 초과";
            else{
                var reading=manualReturn.Observe(engine.HudSource);
                if(!reading.HasValue)return;
                result=reading==HudReading.Town ? "마을 화면 확인" : "캐릭터 사망 화면 감지";
            }
            manualReturn=null;
            activity.Write("직접 귀환",result+" · 귀환 보호 종료");
        }

        // Keep the original binding until the key is released. A new game window
        // must never receive a pending return from an earlier run.
        sealed class ReturnRequest
        {
            internal Target Game;
            internal AimSession Aim;
            internal AimSession.GameArea Area;
            internal Keys Key;
            internal bool Direct,Down,Activated;
            internal HudReading? Before;
            internal long Next,Expires;
        }
        ReturnRequest pendingReturn;
        bool Returning { get { return pendingReturn!=null; } }

        // Both kinds of return use identical evidence, freshness and timeout rules.
        ReturnCheck NewReturnCheck(Target game,HudReading? before,long now)
        {
            return new ReturnCheck(before){Game=game,Expires=now+ReturnTimeoutMs,
                Required=Math.Max(2,hudSettings.Confirmations),MaxGap=Math.Max(1000,2*hudSettings.IntervalMs)};
        }

        sealed class ReturnCheck
        {
            internal Target Game;
            internal IHudMonitor Monitor;
            internal string Sent;
            internal long Expires;
            internal int Required,MaxGap;
            long? lastFrame;
            int missing,town,death;
            bool sawFieldOrLoad,alreadyTown;

            internal ReturnCheck(HudReading? before)
            {
                sawFieldOrLoad=before==HudReading.Field;
                alreadyTown=before==HudReading.Town;
            }

            internal HudReading? Observe(IHudMonitor source)
            {
                HudReading reading;
                long stamp;
                if(source==null || !source.TryLatest(out reading,out stamp)){
                    missing=town=death=0;
                    return null;
                }
                // Many UI pulses can read the same capture. Only distinct frames count.
                if(lastFrame.HasValue){
                    if(stamp<=lastFrame.Value)return null;
                    if(stamp-lastFrame.Value>MaxGap)missing=town=death=0;
                }
                lastFrame=stamp;
                if(reading==HudReading.Field)sawFieldOrLoad=true;
                // Sustained HUD loss can indicate loading. Once town is already visible,
                // merely opening and closing a panel is insufficient evidence.
                missing=reading==HudReading.NoHud ? missing+1 : 0;
                if(missing>=2 && !alreadyTown)sawFieldOrLoad=true;
                if(reading==HudReading.Town && !sawFieldOrLoad)alreadyTown=true;
                town=reading==HudReading.Town && sawFieldOrLoad ? town+1 : 0;
                death=reading==HudReading.Death ? death+1 : 0;
                if(town>=Required)return HudReading.Town;
                if(death>=Required)return HudReading.Death;
                return null;
            }
        }
        ReturnCheck returnCheck;
        bool CheckingReturn { get { return returnCheck!=null; } }

        void CancelReturnCheck()
        {
            if(CheckingReturn)EndReturnCheck("확인 중단",false);
        }

        void TickReturnCheck(long now)
        {
            var check=returnCheck;
            if(check==null)return;
            if(Active || Returning || Disposing || IsDisposed || !hudSettings.Enabled || !hudSettings.VerifyReturn){
                CancelReturnCheck();
                return;
            }
            string issue;
            try{
                var game=check.Game;
                issue=now>=check.Expires ? "20초 안에 마을 화면 전환을 확인하지 못했습니다." :
                    target!=game || !game.Valid ? "대상 창 변경" : game.Hidden ? "게임 창 숨김" :
                    game.Minimized ? "게임 창 최소화" : game.Hung ? "게임 창 응답 없음" : null;
                if(issue==null){
                    if(check.Monitor==null)check.Monitor=OpenHud(game.Window,game.Pid);
                    var result=check.Observe(check.Monitor);
                    if(!result.HasValue)return;
                    if(result==HudReading.Death)issue="캐릭터 사망 화면 감지";
                }
            }catch(Exception e){issue="화면 확인 오류 · "+e.Message;}
            EndReturnCheck(issue,true);
        }

        void EndReturnCheck(string issue,bool notify)
        {
            var check=returnCheck;
            returnCheck=null;
            if(check.Monitor!=null)check.Monitor.Dispose();
            string detail=check.Sent+(issue==null ? " · 마을 화면 확인" : " · 귀환 미확인 · "+issue);
            activity.Write("예약 귀환",detail);
            RecordStop("예약 중지 · "+detail);
            if(!notify || Disposing || IsDisposed)return;
            SetNote(detail,issue!=null,true);
            UpdateView();
            if(issue!=null)NotifyProblem("예약 귀환",detail);
            else if(trayIcon!=null && trayIcon.Visible){
                try{trayIcon.ShowBalloonTip(6000,"KeyWindow · 예약 귀환",detail,ToolTipIcon.Info);}
                catch(Exception e){activity.Write("알림 오류",e.Message);}
            }
        }

        void AddReturnKeyMenu()
        {
            returnItem=new ToolStripMenuItem("",null,delegate{
                EditSchedule(()=>new ReturnKeyDialog(returnKey,hudSettings.Enabled && hudSettings.VerifyReturn,
                    IsStopBinding,hudSettings.Enabled),dialog=>{
                    returnKey=dialog.SelectedKey;
                    StartCountdown(clock.ElapsedMilliseconds);
                    RefreshReturnKeyMenu();
                    UpdateMeter();
                    UpdateTray();
                    activity.Write("귀환 키 설정",returnKey==Keys.None ? "끄기" : KeyName(returnKey));
                });
            });
            scheduleItem.DropDownItems.Add(returnItem);
            RefreshReturnKeyMenu();
        }

        void RefreshReturnKeyMenu()
        {
            returnItem.Text="마을 귀환 키 · "+(returnKey==Keys.None ? "끄기" : KeyName(returnKey))+"…";
        }

        bool PrepareIdleReturn(ReturnRequest request)
        {
            // A stopped engine can refer to an earlier run. Use only the current
            // binding, its actual display mode and a fresh size check, with no aim.
            var game=request.Game;
            if(game==null || game!=BoundGame || request.Key==Keys.None)return false;
            CancelReturnCheck();
            try{
                game.CheckAvailable();
                if(osdLocked)throw new InvalidOperationException("Windows 잠금 상태");
                if(OriginalRunning())throw new InvalidOperationException("기존 INPUT 실행 중");
                HudReading reading;
                long stamp;
                if(hudSettings.Enabled && idleGame==game && idleHud!=null && idleHud.TryLatest(out reading,out stamp)){
                    if(hudSettings.VerifyReturn)request.Before=reading;
                    if(reading==HudReading.Death && hudSettings.StopOnDeath){
                        bool? center;
                        idleHud.BlockReason(out center);
                        if(idleHud.Action==HudAction.Stop){StopForDeath();return false;}
                    }
                }
                ReleaseIdleHud();
                if(game.Minimized)parking.ObserveMinimize(game);
                request.Area=new AimSession.GameArea(parking.SavedSize){Log=activity.Write};
                RestoreGame("예약 귀환");
                request.Area.Verify(game);
                request.Direct=AimSession.DetectDisplay(game)!=GameDisplay.Windowed;
                return true;
            }catch(Exception e){
                Fail(new InvalidOperationException("예약 귀환 생략 · "+e.Message,e));
                UpdateView();
                return false;
            }
        }

        void StopAndReturn(long now)
        {
            var game=target;
            var request=new ReturnRequest{Game=game,Key=returnKey,Next=now+350,Expires=now+2000};
            if(Active){
                if(engine.DeathConfirmed){StopForDeath();return;}
                var inProgress=manualReturn;
                request.Aim=aim;
                request.Area=engine.Area;
                request.Direct=engine.ForegroundOnly;
                // Never wait for a frame or postpone the scheduled stop.
                if(returnKey!=Keys.None && hudSettings.Enabled && hudSettings.VerifyReturn)
                    request.Before=engine.LatestHud;
                if(!Stop("예약 시간이 되어 중지했습니다.","예약 중지"))return;
                if(returnKey==Keys.None || game==null || !game.IsGame || game.Demo){
                    activity.Write("예약 중지","귀환 생략 · "+(returnKey==Keys.None ? "귀환 키 끄기" : "게임 미지정 또는 테스트"));
                    return;
                }
                // A second return key can interrupt a portal the player is casting.
                // Honor the stop but keep the original confirmation deadline.
                if(inProgress!=null && inProgress.Game==game && now<inProgress.Expires){
                    inProgress.Sent="직접 귀환 중 · 귀환 키 추가 전송 생략";
                    activity.Write("예약 중지",inProgress.Sent);
                    RecordStop("예약 중지 · "+inProgress.Sent);
                    if(hudSettings.Enabled && hudSettings.VerifyReturn){
                        returnCheck=inProgress;
                        TickReturnCheck(now);
                    }
                    UpdateView();
                    return;
                }
            }else if(!PrepareIdleReturn(request))return;

            // Let Windows finish restoring the game and processing queued key-ups.
            // Do not wait for a later session or try to cast more than once.
            pendingReturn=request;
            activity.Write("예약 중지","귀환 키 "+KeyName(request.Key)+" 전송 대기 · "+TargetInfo());
            if(request.Direct && (!game.Foreground || game.Minimized)){
                FinishReturn("전체 화면이나 최대화 상태에서 게임이 비활성이라 귀환 키를 보내지 않았습니다.",true);
                return;
            }
            UpdateView();
        }

        void TickReturn(long now)
        {
            var r=pendingReturn;
            if(now<r.Next)return;
            if(r.Down){
                FinishReturn(null,false,now);
                return;
            }
            try{
                long tickStarted=clock.ElapsedMilliseconds;
                var game=r.Game;
                string issue=now>r.Expires ? "전송 대기 시간 초과" : target!=game ? "대상 창 변경" :
                    !game.Valid ? "게임 창 연결 또는 제목 변경" : game.Hidden ? "게임 창 숨김" : game.Hung ? "게임 창 응답 없음" : null;
                if(issue!=null)throw new InvalidOperationException(issue);
                if(game.Minimized || game.Switching){
                    r.Next=now+100;
                    return;
                }
                if(!game.Foreground){
                    if(r.Direct || AimSession.DetectDisplay(game)!=GameDisplay.Windowed)
                        throw new InvalidOperationException("게임이 비활성 상태여서 귀환 키를 보내지 않았습니다.");
                    int? error;
                    r.Activated=game.BeginBackground(out error);
                    if(!r.Activated && !game.Foreground)
                        throw new InvalidOperationException("귀환 키 전송 전 활성 알림 실패"+(error.HasValue ? " · Win32 "+error : ""));
                }
                if(!game.Valid || game.Minimized || game.Hidden || (r.Direct && !game.Foreground))
                    throw new InvalidOperationException("게임 창이 변경되어 귀환 키를 보내지 않았습니다.");
                r.Area.Verify(game,r.Aim);
                if(!game.Post(r.Key,true,r.Aim))
                    throw new InvalidOperationException("클릭할 게임 좌표가 없어 귀환 버튼을 보내지 않았습니다.");
                r.Down=true;
                r.Next=now+90+(clock.ElapsedMilliseconds-tickStarted);
            }catch(Exception e){FinishReturn(e.Message,true);}
        }

        void FinishReturn(string reason,bool error,long? releasedAt=null)
        {
            var r=pendingReturn;
            pendingReturn=null;
            string key="귀환 키 "+KeyName(r.Key);
            string detail;
            try{
                if(r.Down){
                    r.Game.Post(r.Key,false);
                    detail=reason==null ? key+" 1회 전송 · 게임에서 귀환 여부를 확인하세요." :
                        key+" 누름 전송 후 해제 완료 · "+reason;
                }else detail=key+" 미전송 · "+reason;
            }catch(Exception e){detail=key+" 누름 전송 후 해제 실패 · "+e.Message;error=true;}
            if(r.Activated && !r.Game.EndBackground()){
                detail+=" · 비활성 알림 실패";
                error=true;
            }
            if(releasedAt.HasValue && r.Down && !error && reason==null && hudSettings.Enabled && hudSettings.VerifyReturn){
                returnCheck=NewReturnCheck(r.Game,r.Before,releasedAt.Value);
                returnCheck.Sent=key+" 1회 전송";
                detail=returnCheck.Sent+" · 마을 화면 확인 중";
            }
            ResetSample();
            activity.Write(error ? "귀환 키 오류" : "예약 중지",detail);
            if(Disposing || IsDisposed)return;
            if(error){
                RecordInputError(detail);
                NotifyProblem("마을 귀환 키",detail);
            }
            RecordStop("예약 중지 · "+detail);
            SetNote(detail,error);
            if(CheckingReturn && releasedAt.HasValue)TickReturnCheck(releasedAt.Value);
            UpdateView();
        }
    }
}

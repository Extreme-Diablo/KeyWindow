using System;
using System.Windows.Forms;

namespace KeyWindow
{
    internal sealed partial class MainForm
    {
        Keys returnKey=Keys.T;
        ToolStripMenuItem returnItem;

        // Keep the original binding until the key is released. A new game window
        // must never receive a pending return from an earlier run.
        sealed class ReturnRequest
        {
            internal Target Game;
            internal AimSession Aim;
            internal System.Drawing.Size GameSize;
            internal Keys Key;
            internal bool Direct,Down,Activated;
            internal long Next,Expires;
        }
        ReturnRequest pendingReturn;
        bool Returning { get { return pendingReturn!=null; } }

        void AddReturnKeyMenu()
        {
            returnItem=new ToolStripMenuItem("",null,delegate{
                EditSchedule(()=>new ReturnKeyDialog(returnKey),dialog=>{
                    returnKey=dialog.SelectedKey;
                    RefreshReturnKeyMenu();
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

        void StopAndReturn(long now)
        {
            var game=target;
            var savedAim=aim;
            var size=engine.GameSize;
            bool direct=engine.ForegroundOnly;
            if(!Stop("예약 시간이 되어 중지했습니다.","예약 중지"))return;
            if(returnKey==Keys.None || game==null || !game.IsGame || game.Demo){
                activity.Write("예약 중지","귀환 생략 · "+(returnKey==Keys.None ? "귀환 키 끄기" : "게임 미지정 또는 테스트"));
                return;
            }

            // Let Windows finish restoring the game and processing queued key-ups.
            // Do not wait for a later session or try to cast more than once.
            pendingReturn=new ReturnRequest{Game=game,Aim=savedAim,GameSize=size,Key=returnKey,Direct=direct,Next=now+350,Expires=now+2000};
            activity.Write("예약 중지","귀환 키 "+KeyName(returnKey)+" 전송 대기 · "+TargetInfo());
            if(direct && (!game.Foreground || game.Minimized)){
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
                FinishReturn(null,false);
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
                AimSession.VerifyClient(game,r.GameSize);
                if(!game.Post(r.Key,true,r.Aim))
                    throw new InvalidOperationException("클릭할 게임 좌표가 없어 귀환 버튼을 보내지 않았습니다.");
                r.Down=true;
                r.Next=now+90+(clock.ElapsedMilliseconds-tickStarted);
            }catch(Exception e){FinishReturn(e.Message,true);}
        }

        void FinishReturn(string reason,bool error)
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
            ResetSample();
            activity.Write(error ? "귀환 키 오류" : "예약 중지",detail);
            if(Disposing || IsDisposed)return;
            if(error){
                RecordInputError(detail);
                NotifyProblem("마을 귀환 키",detail);
            }
            RecordStop("예약 중지 · "+detail);
            SetNote(detail,error);
            UpdateView();
        }
    }
}

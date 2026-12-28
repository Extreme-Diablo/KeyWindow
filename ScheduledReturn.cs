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
                if(Returning || busy || choosingTime || !Enabled)return;
                choosingTime=true;
                try{
                    ShowHelper();
                    using(var dialog=new ReturnKeyDialog(returnKey)){
                        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                        returnKey=dialog.SelectedKey;
                        RefreshReturnKeyMenu();
                        activity.Write("귀환 키 설정",returnKey==Keys.None ? "끄기" : KeyName(returnKey));
                    }
                }finally{choosingTime=false;}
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
            if(returnKey==Keys.None || game==null || !game.IsGame || game.Demo)return;

            // Let Windows finish restoring the game and processing queued key-ups.
            // Do not wait for a later session or try to cast more than once.
            pendingReturn=new ReturnRequest{Game=game,Aim=savedAim,GameSize=size,Key=returnKey,Direct=direct,Next=now+350,Expires=now+2000};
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
                if(now>r.Expires || target!=game || !game.Valid || game.Hidden || game.Hung)
                    throw new InvalidOperationException("게임 창 상태를 확인할 수 없어 귀환 키를 보내지 않았습니다.");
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
            try{
                if(r.Down)r.Game.Post(r.Key,false);
            }catch(Exception e){reason="귀환 키 해제 실패 · "+e.Message;error=true;}
            if(r.Activated && !r.Game.EndBackground()){
                reason=(reason==null ? "귀환 키 전송 후" : reason)+" · 비활성 알림 실패";
                error=true;
            }
            ResetSample();
            string detail=reason ?? "귀환 키 "+KeyName(r.Key)+" 1회 전송 · 게임에서 귀환 여부를 확인하세요.";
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

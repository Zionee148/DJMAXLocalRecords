using System.Diagnostics;
using System.Runtime.InteropServices;
namespace LadderRecords;

// 게임 창 따라가기.
// 독점 전체화면의 게임 위에 밴 점수표가 보인 것은 게임을 켠 뒤 다른 창으로 한 번도 옮기지 않았을 때뿐이었다.
// 그래서 앱을 게임보다 먼저 켜 두면, 게임이 켜질 때 '게임 창'에 디맥 창을 스스로 고른다(사용자가 앱 창을 누르지 않아도 되게).
// 1초마다 지금 고른 창을 보고, 바꿀 수 있는 창이면 게임의 주 창으로 바꾼다:
//   - 앱이 스스로 고른 창(켤 때·'목록 갱신'·이 따라가기): 닫혔거나 숨었거나 게임의 창이 아니면 바꾼다.
//     게임의 창이어도 캡처하기에 작은 창이면(TooSmall) 같은 게임의 맨 앞 창이 그 창이 아니고 캡처할 수 있을 때(Capturable) 그 창으로 바꾼다
//     (게임이 작은 창을 먼저 띄우고 플레이 창을 따로 띄우는 경우. 디맥에서 본 적은 없다)
//   - 사용자가 목록에서 고른 창: 그 창이 닫히거나 숨을 때만 바꾼다. 일부러 다른 창을 골랐으면 그대로 두고,
//     게임 창을 골랐으면 게임을 다시 켤 때 새 창을 따라간다
//   - 그 밖의 창(개발용 검사가 넣은 창)은 바꾸지 않는다
// 점수를 확인하거나 저장 확인이 떠 있는 동안(창을 바꾸면 진행 중인 요청이 버려진다), 목록을 펼친 동안, 업데이트·복구를 시작한 뒤, V아카이브·컬렉션 가져오기 창이 떠 있는 동안에는 바꾸지 않는다.
// 앱 창을 앞으로 올리거나 활성화하지 않는다: 목록과 고른 항목만 바꾸고 진단 기록에 한 줄을 남긴다(상태 글도 바꾸지 않는다).
// 목록을 다시 만든 뒤 고른 창이 그대로면 바뀐 것으로 치지 않는다: 인식을 지우지 않고 기록도 남기지 않는다.
// 맨 앞 창을 확인할 때 읽은 창 목록으로 목록을 다시 만든다: 다시 읽으면 그 사이 맨 앞 창이 바뀌어 확인하지 않은 창을 고를 수 있다.
// 확인한 뒤 그 창의 상태가 바뀌는 것은 다음 확인(1초 뒤)에서 본다.
partial class MainForm
{
 readonly System.Windows.Forms.Timer windowTimer=new(){Interval=1000};
 WindowItem? autoWindow,userWindow;   // 앱이 스스로 고른 항목, 사용자가 목록에서 고른 항목
 int autoGame;   // 앱이 고른 항목이 게임의 창이면 그 게임 프로세스의 번호(아니면 0). 이것을 알면 매초 프로세스 목록을 훑지 않는다
 bool listing;   // 목록을 다시 만드는 동안: 그 사이의 선택 바뀜은 한 번으로 친다(WindowChanged)
 /// <summary>게임 프로세스의 번호(없으면 0). 개발용 검사가 바꿔 넣는다.</summary>
 internal Func<int> FindGameProcess=()=>SteamPresence.Find(0);
 /// <summary>창 목록(MainWindows)을 읽는다. 개발용 검사가 읽은 뒤에 창을 바꿔 경합을 만든다.</summary>
 internal Func<Dictionary<int,IntPtr>> ReadWindows=MainWindows;
 [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);

 void StartFollowingGame()
 {
  windows.SelectionChangeCommitted+=(_,_)=>UserPickedWindow();
  windowTimer.Tick+=(_,_)=>FollowGame();windowTimer.Start();FormClosed+=(_,_)=>windowTimer.Dispose();
 }
 // 사용자가 목록에서 고른 것(마우스·키보드. 코드로 고른 것에는 불리지 않는다)
 void UserPickedWindow(){userWindow=windows.SelectedItem as WindowItem;autoWindow=null;autoGame=0;}
 static int ProcessOf(IntPtr h){GetWindowThreadProcessId(h,out uint process);return (int)process;}
 static bool LiveWindow(IntPtr h)=>IsWindow(h)&&IsWindowVisible(h);
 // 캡처에 쓰기에 작은 창: 안쪽이 100×100 미만(CaptureFrame 이 거절하는 크기). 최소화한 창은 작다고 보지 않는다
 // (독점 전체화면에서 다른 창으로 옮기면 게임 창이 최소화되는 것이 보통이다. 그때 다시 고르면 매번 인식을 지운다)
 static bool TooSmall(IntPtr h)=>!IsIconic(h)&&GetClientRect(h,out var r)&&(r.Right<100||r.Bottom<100);
 // 옮겨 갈 창으로 쓸 수 있는 창: 최소화되지 않았고 안쪽 크기를 읽어 100×100 이상(최소화했거나 크기를 못 읽는 창으로는 옮기지 않는다)
 static bool Capturable(IntPtr h)=>!IsIconic(h)&&GetClientRect(h,out var r)&&r.Right>=100&&r.Bottom>=100;

 void FollowGame()
 {
  if(IsDisposed||Disposing||Checking||session.Pending!=null||windows.DroppedDown||updating||importing||collecting)return;
  var current=windows.SelectedItem as WindowItem;
  bool alive=current!=null&&LiveWindow(current.Handle);
  if(current!=null)
  {
   if(ReferenceEquals(current,userWindow)){if(alive)return;}
   else if(ReferenceEquals(current,autoWindow)){if(alive&&autoGame!=0&&ProcessOf(current.Handle)==autoGame&&!TooSmall(current.Handle))return;}
   else return;
  }
  int game;try{game=FindGameProcess();}catch{return;}   // 알아내지 못하면 다음에 다시 본다
  if(game==0)return;
  bool mine=alive&&ProcessOf(current!.Handle)==game;
  if(mine)   // 이미 게임의 창이다(사용자가 고른 것이면 위에서 돌아갔다)
  {
   if(ReferenceEquals(current,autoWindow))autoGame=game;
   if(!TooSmall(current!.Handle))return;
  }
  var main=ReadWindows();   // 이것으로 확인하고 이것으로 고른다
  if(mine){if(!main.TryGetValue(game,out var top)||top==current!.Handle||!Capturable(top))return;}   // 작은 창이면 같은 게임의 맨 앞 창이 다르고 캡처할 수 있을 때만 바꾼다
  else if(!main.ContainsKey(game))return;   // 게임은 켜졌지만 아직 창이 없다
  string? before=current?.Name;
  if(!ListWindows(game,true,main)||autoGame!=game)return;   // 고른 창이 그대로면 아무 일도 없던 것으로 친다
  try{scoreLog.Write("game-window",new{title=autoWindow?.Name,before,why=current==null?"없음":!alive?"닫힘":mine?"작은 창":"게임 아님",detecting=session.Running});}catch{}
 }
 // 창 목록을 다시 만들고 게임의 창을 고른다(없으면 첫 창). game: 게임 프로세스의 번호(0 이면 없음). 이 프로그램의 창은 넣지 않는다.
 // 목록의 순서는 프로세스 목록(Process.GetProcesses)의 순서다. 고른 창이 바뀌었으면 바뀜을 한 번 처리한다(지우고 다시 넣는 사이의 바뀜은 세지 않는다).
// 바뀜: 따라가기(sameHandle)는 고른 창의 핸들이 달라졌을 때, '목록 갱신'과 켤 때는 늘(같은 창을 다시 골라도 전처럼 인식을 처음부터). 바꿨으면 참.
// windowsRead: 따라가기가 확인에 쓴 창 목록(MainWindows). 없으면 여기서 읽는다
 bool ListWindows(int game,bool sameHandle=false,Dictionary<int,IntPtr>? windowsRead=null)
 {
  var before=windows.SelectedItem;WindowItem? pick=null,first=null;var main=windowsRead??ReadWindows();
  listing=true;
  try
  {
   windows.Items.Clear();
   foreach(var process in Process.GetProcesses())try{using(process){if(process.Id==Environment.ProcessId||!main.TryGetValue(process.Id,out var handle))continue;var item=new WindowItem(handle,WindowTitle(handle));windows.Items.Add(item);first??=item;if(pick==null&&game!=0&&process.Id==game)pick=item;}}catch{}
   windows.SelectedItem=pick??first;
  }
  finally{listing=false;}
  autoWindow=windows.SelectedItem as WindowItem;userWindow=null;autoGame=pick!=null?game:0;
  bool changed=sameHandle?(before as WindowItem)?.Handle!=autoWindow?.Handle:!ReferenceEquals(before,windows.SelectedItem);
  if(changed)WindowChanged();
  return changed;
 }
 void WindowChanged(){epoch++;if(session.Pending==null){EndScorePlay("게임 창 변경");ResetRecognition();}}
}

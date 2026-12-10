using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace LadderRecords;

// 밴 점수표(v1.3.0). 화면에 보이는 이름은 '밴 화면 하드·맥스'다(코드는 작업 이름 '밴 점수표'를 그대로 쓴다).
// 켜고 끄는 설정은 없다. 감지 중에 전용 키(기본 Ctrl+F6)를 누르면 래더·버서스의 밴 화면에서 후보 다섯의 곡·버튼·패턴을 읽어
// 지금 프로필의 하드·맥스판정 최고 SCORE 를 재킷 오른쪽에 보인다.
// 화면 한 장을 읽는 법과 여러 장으로 정하는 규칙은 BanReader.cs, 그림과 창은 BanSheet.cs.
//
//   - 평소에는 화면을 읽지 않는다. 키를 누른 뒤부터 캡처한 화면을 장마다 읽는다(CaptureTick → OfferBan). 감지가 켜져 있어야 한다(화면을 그때만 받는다).
//     플레이 SCORE 추적과 리절트 등록에는 손대지 않는다. 기록도 읽기만 한다. 그래서 점수를 확인하는 중이나 저장 확인이 떠 있을 때도 열고 닫을 수 있다.
//   - 곡까지 정해진 칸이 셋이면 점수표를 연다(BanWatch). 정해진 칸은 잠근다(다시 읽지 않는다). 나머지 칸은 닫을 때까지 읽히는 대로 채우고,
//     누른 뒤 3초가 지나도 못 정한 칸은 '인식 실패'로 둔다(그 뒤에 읽히면 바뀐다).
//     누른 뒤 2초 안에 열지 못하면 요청을 끝내고 상태 줄에 알린다(밴 화면이 아니다). 2초가 지난 뒤 처음 들어온 장에서 세 칸이 정해지면 그 장으로는 연다(BanWatch.Offer).
//   - 닫는 때: 같은 키를 다시 눌렀다 / 후보의 띠가 0.5초 동안 보이지 않는다 / 놓쳐도, 점수표를 연 뒤에 Steam 이 곡을 새로 알렸다(첫 라운드 곡. 연 때와 다른 곡이 뜨거나,
//     곡 정보가 비었다가 다시 뜬다. 연 때 이미 있던 곡 정보로는 닫지 않는다) /
//     읽은 화면이 1초 동안 없다(게임 창을 내렸다 등) / 감지를 멈추거나 새로 감지했다 / 프로필·게임 창을 바꿨다.
//     저장 확인에서 저장해도 닫지 않는다(저장은 기록만 바꾼다. 보이는 값은 새 기록으로 바뀐다).
// 점수표는 두 군데에 보인다: 게임 창 위의 투명 창(BanSheet)과 OBS 용 투명 페이지(http://127.0.0.1:포트/ban. 게임 영상만 잡는 방송에서 게임 소스와 같은 크기로 겹친다).
// 이 PC 의 주소는 주 화면 OBS 주소 아래에 보인다(banAddressBox). 송출 PC 는 송출용 주소 아래의 ban 을 쓴다(OverlayServer.Outer.cs. 송출 PC용 주소 줄의 '밴 화면 복사', MainForm.Sender.cs).
partial class MainForm
{
 internal const string BanNotFound="밴 화면을 찾지 못했습니다. 래더·버서스의 밴 화면에서 다시 눌러 주세요.",BanNeedsDetection="밴 화면 하드·맥스는 감지를 시작한 뒤에 열 수 있습니다.",
  NoBanJackets="밴 화면 하드·맥스의 판독 파일이 없습니다. 프로그램 파일이 빠졌을 수 있습니다. 프로그램을 새로 받아 설치해 주세요.";
 /// <summary>읽은 화면이 이만큼(초) 없으면 열린 점수표를 닫는다. 열기 전이면 기한(BanWatch.Wait)에 이만큼을 더 기다린 뒤 요청을 끝낸다</summary>
 internal const double BanIdle=1.0;
 sealed class BanRequest
 {
  public string ProfileId="";public long PressedAt,SightAt;public IntPtr Window;
  public string? SteamKey;   // 점수표를 연 때 Steam 이 알리던 곡(없으면 null). 연 뒤에 이것과 다른 곡이 뜨면 닫는다
  public bool SteamSeen,SteamGap;   // 연 뒤 Steam 을 읽었는가(연 때 읽지 못했으면 처음 읽은 것을 기준으로 둔다), 연 뒤 곡 정보가 빈 적이 있는가(다시 뜨면 같은 곡이어도 닫는다)
  public BanWatch Watch=null!;public int Frames;public bool Open;
 }
 InputBox banAddressBox=null!;   // 주 화면 OBS 주소 아래의 밴 화면 주소(주 화면을 만들 때 넣는다)
 BanRequest? activeBan;BanSheet? banSheet;
 BanJackets? banJackets;HashSet<(int Song,int Button,string Pattern)>? banCharts;Dictionary<int,string>? banSongs;byte[]? banPixels;bool banBusy;string? banErrorLogged;

 // ── 요청 ──
 // 밴 점수표 키: 열려 있거나 밴 화면을 확인하는 중이면 닫고, 아니면 요청을 연다
 void ToggleBan()
 {
  if(activeBan!=null){EndBan("키");return;}
  if(!session.Running||windows.SelectedItem is not WindowItem window)throw new Exception(BanNeedsDetection);
  try{banJackets??=BanJackets.Load();}
  catch(Exception e){if(banErrorLogged!=e.Message){banErrorLogged=e.Message;try{scoreLog.Write("ban-unavailable",new{message=e.Message});}catch{}}throw new Exception(NoBanJackets);}
  if(banCharts==null)
  {
   banCharts=catalog.Songs.SelectMany(s=>s.Charts.Select(c=>(s.SourceId,c.Button,c.Pattern))).ToHashSet();
   banSongs=new();foreach(var song in catalog.Songs)banSongs.TryAdd(song.SourceId,song.Id);
  }
  long now=Stopwatch.GetTimestamp();
  activeBan=new(){ProfileId=store.Active.Id,PressedAt=now,SightAt=now,Window=window.Handle,Watch=new(now/(double)Stopwatch.Frequency)};
 }
 // epoch 는 보지 않는다: 저장 확인의 '저장'도 epoch 를 올리지만 기록만 바꾼다(열린 점수표를 닫지 않는다).
 // 감지 중지·시작·새로 감지는 EndBan 을 직접 부르고(ForgetPlay), 기어 위치는 밴 화면을 읽는 데 쓰지 않는다
 bool BanCurrent(BanRequest request)=>!IsDisposed&&!Disposing&&session.Running&&request.ProfileId==store.Active.Id
  &&windows.SelectedItem is WindowItem window&&window.Handle==request.Window;
 // 0.1초마다(CaptureTick 의 처음). 화면이 안 들어와도 기한은 지나가고, 게임 창이 움직이면 점수표가 따라간다
 void PollBan()
 {
  if(activeBan is not {} request)return;
  if(!BanCurrent(request)){EndBan("상태 바뀜");return;}
  if(!request.Open)
  {
   if(Stopwatch.GetElapsedTime(request.PressedAt).TotalSeconds>=BanWatch.Wait+BanIdle){EndBan("화면 없음");Alert(BanNotFound);}
   return;
  }
  if(Stopwatch.GetElapsedTime(request.SightAt).TotalSeconds>=BanIdle){EndBan("화면 없음");return;}
  if(SteamAnnounced(request)){EndBan("곡 정보");return;}
  ShowBan(request);
 }
 // 캡처한 화면 한 장을 읽는다. 화면의 바이트는 여기서(화면 스레드에서) 복사하고, 읽는 것은 다른 스레드에서 한다. 앞의 것을 읽는 중이면 이 장은 건너뛴다
 async void OfferBan(BanRequest request,Bitmap frame,long at)
 {
  if(banBusy||at<request.PressedAt||banJackets is not {} jackets||banCharts is not {} charts)return;
  if(frame.Width!=BanScreen.Width||frame.Height!=BanScreen.Height)return;
  var pixels=banPixels??=new byte[BanScreen.Width*BanScreen.Height*4];
  var data=frame.LockBits(new Rectangle(0,0,frame.Width,frame.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
  try{int stride=frame.Width*4;for(int y=0;y<frame.Height;y++)Marshal.Copy(data.Scan0+y*data.Stride,pixels,y*stride,stride);}
  finally{frame.UnlockBits(data);}
  banBusy=true;var settled=request.Watch.Settled;   // 잠근 칸은 재킷을 다시 견주지 않는다
  try{
   var sight=await Task.Run(()=>BanScreen.Read(pixels,jackets,(song,button,pattern)=>charts.Contains((song,button,pattern)),settled));
   if(!IsDisposed&&!Disposing)OnBanSight(request,at,sight);
  }catch(Exception e){if(banErrorLogged!=e.Message){banErrorLogged=e.Message;try{scoreLog.Write("ban-error",new{message=e.Message});}catch{}}}
  finally{banBusy=false;}
 }
 void OnBanSight(BanRequest request,long at,BanSight sight)
 {
  if(!ReferenceEquals(activeBan,request))return;   // 닫았거나 다른 요청이다
  if(!BanCurrent(request)){EndBan("상태 바뀜");return;}
  request.Frames++;request.SightAt=Stopwatch.GetTimestamp();
  switch(request.Watch.Offer(at/(double)Stopwatch.Frequency,sight))
  {
   case BanStep.Open:request.Open=true;SteamAnnounced(request);LogBan(request,"Opened","세 칸 이상");ShowBan(request);break;   // 연 때의 곡 정보를 기준으로 둔다
   case BanStep.Close:EndBan("후보 사라짐");break;
   case BanStep.Fail:EndBan("밴 화면 아님");Alert(BanNotFound);break;
   default:ShowBan(request);break;   // 칸이 채워졌거나, '인식 실패'로 바꿀 때가 됐거나, 게임 창이 움직였을 수 있다
  }
 }

 // 점수표를 연 뒤 Steam 이 곡을 새로 알렸는가(첫 라운드 곡이 뜨면 닫는다. 연 때 이미 있던 곡 정보로는 닫지 않는다).
 // 처음 읽은 곡 정보(없음도)를 기준으로 두고, 그와 다른 곡이 뜨거나 곡 정보가 비었다가 다시 뜨면 참이다. Steam 을 읽지 못하는 동안은 기준도 판단도 미룬다
 bool SteamAnnounced(BanRequest request)
 {
  var steamNow=ReadSteamSnapshot();if(!steamNow.Available)return false;
  string? key=steamNow.Chart?.Key;
  if(!request.SteamSeen){request.SteamSeen=true;request.SteamKey=key;return false;}
  if(key==null){request.SteamGap=true;return false;}
  return key!=request.SteamKey||request.SteamGap;
 }

 // ── 보이기 ──
 /// <summary>게임 화면이 놓인 자리(화면 좌표). 창이 내려가 있으면 거짓</summary>
 protected virtual bool GameArea(IntPtr window,out Rectangle area)
 {
  area=default;
  if(IsIconic(window)||!GetClientRect(window,out var r)||r.Right<100||r.Bottom<100)return false;
  var corner=new Pt();ClientToScreen(window,ref corner);area=new(corner.X,corner.Y,r.Right,r.Bottom);return true;
 }
 /// <summary>지금 보일 다섯 칸. 정해진 칸은 지금 프로필의 하드·맥스판정 최고 SCORE 와 그 기록을 낸 날, 못 정한 칸은 때가 되면 '인식 실패', 그 전에는 비운다</summary>
 BanCell?[] BanCells(BanRequest request)
 {
  bool late=request.Watch.Late(Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency);var cells=new BanCell?[BanScreen.Slots];
  for(int slot=0;slot<cells.Length;slot++)
  {
   if(request.Watch.Cards[slot] is {Song:int song,Button:int button,Pattern:string pattern}&&banSongs!.TryGetValue(song,out var id))
    cells[slot]=BanCell.Of(store.Best($"{id}|{button}|{pattern}|하드"),store.Best($"{id}|{button}|{pattern}|맥스"));
   else if(late)cells[slot]=new(null,null,true);
  }
  return cells;
 }
 // 열린 점수표를 지금 값과 지금 게임 창의 자리로 맞춘다. 달라진 것이 없으면 다시 그리지 않는다
 void ShowBan(BanRequest request)
 {
  if(!request.Open)return;
  if(!GameArea(request.Window,out var game)){EndBan("게임 창 없음");return;}
  var cells=BanCells(request);banSheet??=new BanSheet();
  if(banSheet.ShownAt==BanSheetArt.Place(game)&&banSheet.Cells.SequenceEqual(cells))return;
  try{banSheet.Present(game,cells);}
  catch(Exception e){if(banErrorLogged!=e.Message){banErrorLogged=e.Message;try{scoreLog.Write("ban-error",new{message=e.Message});}catch{}}EndBan("표시 실패");return;}   // 타이머에서 불린다: 그리다 난 오류를 밖으로 내보내지 않는다
  server.SetBan(new{open=true,cells=cells.Select(c=>c is {} cell?new{hard=cell.Hard,max=cell.Max,failed=cell.Failed,hardDay=BanSheetArt.DayText(cell.HardDay),maxDay=BanSheetArt.DayText(cell.MaxDay)}:null).ToArray()});
 }
 /// <summary>요청을 끝내고 점수표를 닫는다. 뒤늦게 온 판독은 요청이 달라 반영되지 않는다</summary>
 void EndBan(string why)
 {
  var request=activeBan;if(request==null)return;
  activeBan=null;
  LogBan(request,request.Open?"Closed":"Ended",why);
  if(!request.Open)return;
  banSheet?.Conceal();server.SetBan(new{open=false});
 }
 void LogBan(BanRequest request,string state,string why)
 {
  try{scoreLog.Write("ban",new{state,why,seconds=Math.Round(Stopwatch.GetElapsedTime(request.PressedAt).TotalSeconds,2),frames=request.Frames,
   cards=request.Watch.Cards.Select(c=>c is {} card?$"{card.Button}|{card.Pattern}|{card.Song}":"-").ToArray()});}catch{}
 }
}

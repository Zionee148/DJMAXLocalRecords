using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;
using DjmaxScore;
namespace LadderRecords;

// 리절트 등록(v1.3.0). 전용 키(기본 Ctrl+F7)를 누르면 리절트 화면(프리스타일·프리매치)이나 래더·버서스의 점수표에서 본인 최종 SCORE 를 읽어 기존 저장 확인을 연다.
// 화면 한 장을 읽는 법과 여러 장으로 최종값을 정하는 규칙은 ResultReader.cs.
//
//   - 대상은 확정된 판(곡·버튼·난이도·판정이 고정된 판)이고, 없으면 직전에 확정된 판이다(lockedPlay).
//     직전 판은 다음 판의 플레이 SCORE 자리가 고정되는 순간 후보에서 뺀다(그 뒤의 키는 '등록할 패턴이 없습니다').
//     자리 고정 알림이 온 때(ScoreLink.Changed), 0.1초 타이머(PollResult), 화면 한 장의 판독이 끝난 때(OnResultSight) 모두 본다: 판독이 타이머보다 먼저 와도 지난 판으로 저장 확인을 열지 않고,
//     알림 뒤 타이머 전에 다음 판의 탐색이 시작돼도 놓치지 않는다.
//   - 곡 감지 흐름(Tick)이 쉬는 동안(점수 확인·저장 확인)이나 화면을 읽는 사이에 본 곡의 끝도 그 자리에서 판을 끝내고 기억한다(SeeSteam).
//     Tick 이 다시 돌 때 곡 정보가 비었을 때처럼 판정·동명곡부터 다시 보고, 그 전에는 플레이 등록 키를 받지 않는다.
//     어느 흐름이 먼저 보든 열린 플레이 등록 요청은 그때까지 받은 화면으로 마치고, SCORE 모듈의 판은 요청이 닫힌 뒤 끝낸다(다음 판은 새 번호로).
//     이미 끝난 판의 확인을 저장하면 저장 표시는 그 판에만 남기고 곡 감지의 '다음 곡을 기다림'은 걸지 않는다.
//     SCORE 모듈의 판은 모듈이 보는 판의 곡 키와 견주어 끝낸다(같은 곡이 이어 보이면 그대로, B → C → B 는 새 판). 끝난 판을 저장해도 지금 곡의 동명곡 소리 확인은 그대로 둔다.
//   - 요청이 열려 있는 동안 캡처한 화면을 장마다 읽는다(CaptureTick → OfferResult). 플레이 SCORE 추적은 그대로 계속한다(ScoreLink 를 건드리지 않는다).
//   - 최종값이 정해지기 전에 플레이 등록 키를 누르면 리절트 요청을 끝내고 플레이 SCORE 로 등록한다(Action). 뒤늦게 온 판독은 요청이 달라 버려진다.
//   - 최종값이 먼저 정해지면 저장 확인을 연다. 그 판은 플레이 등록 키로 다시 등록하지 않는다(ResultTaken). 한 판은 두 키를 통틀어 한 번만 저장한다(Saved).
//   - 기한(ResultWait)까지 정하지 못하면 리절트 요청만 끝낸다. 플레이 추적에는 손대지 않는다.
//     실패 안내는 3초 보이지만, 그동안에도 플레이 등록 키·리절트 등록 키와 두 단추를 받는다(안내를 걷고 새로 시작한다. ResultFailing).
// 점수를 확인하는 동안의 화면(상태 줄, 오버레이의 '점수 확인 중', 막히는 조작)은 플레이 등록과 같다(Checking).
partial class MainForm
{
 /// <summary>확정된 판 하나. 곡 감지 흐름(Tick)이 곡과 판정을 고정할 때 만들고, 그 판이 끝난 뒤에도(Open 이 꺼진 뒤에도) 리절트 등록의 대상으로 남는다</summary>
 sealed class LockedPlay
 {
  public Selection Chart=null!;public string SteamKey="",Mode="";public int PlaySerial;public RateSource Source;
  public bool Open=true,Saved,ResultTaken;
 }
 sealed class ResultRequest
 {
  public int Epoch;public LockedPlay Play=null!;public string ProfileId="";public long PressedAt;public DateTime PressedUtc;public ResultSide Side;
  public readonly ResultWatch Watch=new();public readonly CancellationTokenSource Cancellation=new();
  public bool Failed;public int Frames,Seen;
 }
 LockedPlay? lockedPlay;ResultRequest? activeResult;(CapturedRecord Record,LockedPlay Play)? resultPending;
 ResultDigits? resultDigits;byte[]? resultPixels;bool resultBusy;string? resultErrorLogged;
 /// <summary>리절트 판독의 최대 대기 시간(초). 키를 누른 뒤 이만큼 지나도록 최종값을 정하지 못하면 요청을 끝낸다.
 /// 기한은 8초다. 화면이 보이기 시작한 뒤 확정까지는 길어야 3초라, 결과 화면이 뜨기 약 5초 전의 누름까지 든다</summary>
 internal const double ResultWait=8;
 internal const string NoResultPlay="등록할 패턴이 없습니다.",ResultSaved="이 판은 이미 저장했습니다.",ResultChecking="리절트 점수를 확인하고 있습니다…",
  ResultUnread="리절트 점수를 확인하지 못했습니다",ResultAdvice="리절트 화면이나 점수표에 본인 SCORE가 보일 때 다시 눌러 주세요.",
  ResultTaken="이 판은 리절트 점수로 저장 확인을 열었습니다. 다시 등록하려면 리절트 등록 키를 눌러 주세요.",
  NoResultDigits="리절트 판독 파일이 없습니다. 프로그램 파일이 빠졌을 수 있습니다. 프로그램을 새로 받아 설치해 주세요.";
 /// <summary>점수를 확인하는 중인가(플레이 등록이든 리절트 등록이든). 그동안 곡 감지 흐름이 쉬고 프로필·기어·게임 창을 바꾸는 조작이 막힌다</summary>
 bool Checking=>activeRegistration!=null||activeResult!=null;
 /// <summary>리절트 요청이 실패해 안내만 보이는 중인가(3초). 그동안에도 플레이 등록·리절트 등록의 키와 단추는 받는다: 안내를 걷고 새로 시작한다(Action, RefreshState)</summary>
 bool ResultFailing=>activeResult is {Failed:true}&&activeRegistration==null&&session.Pending==null;

 // ── 확정된 판 ──
 // 곡 감지 흐름이 곡과 판정을 고정할 때마다 부른다. 같은 판이면 그대로 두고(판정이 바뀌면 그 값만 고친다), 다른 판이면 새로 만든다.
 // 판은 Steam 곡 정보와 SCORE 모듈의 판 번호로 가린다. 모듈이 그 곡의 판을 아직 열지 않았으면 번호를 0 으로 두었다가 열리면 채운다.
 // 모듈에 그 곡의 판이 지금 없으면(serial 0) 이미 붙은 번호는 그대로 둔다: 화면을 읽는 사이 캡처 쪽이 곡 정보가 빈 것을 먼저 보고 판을 끝냈어도 그 판의 번호를 잃지 않는다.
 void NotePlay(Selection chart,SteamChart steam)
 {
  int serial=scoreLink.PlayKey==steam.Key?scoreLink.PlaySerial:0;
  if(lockedPlay is {Open:true} p&&p.SteamKey==steam.Key&&(p.PlaySerial==serial||p.PlaySerial==0||serial==0)){if(serial!=0)p.PlaySerial=serial;p.Chart=chart;p.Mode=steam.Mode;p.Source=rateSource;return;}
  lockedPlay=new(){Chart=chart,SteamKey=steam.Key,Mode=steam.Mode,PlaySerial=serial,Source=rateSource};
 }
 /// <summary>곡 정보가 비거나 바뀌었다: 그 판은 끝났다. 직전에 확정된 판으로 남는다.
 /// 곡 감지 흐름(Tick)이 쉬는 동안에도 곡 정보가 비거나 바뀌면 부른다(SeeSteam): 번호가 0 인 판의 확인을 열어 둔 채 같은 패턴의 다음 판이 시작돼도, 다음 판이 이 판에 합쳐져 저장 표시를 물려받지 않는다</summary>
 void ClosePlay(){if(lockedPlay!=null)lockedPlay.Open=false;}
 /// <summary>곡 감지 흐름(Tick)이 아직 처음부터 보지 않은 곡의 끝. 쉬는 동안(점수 확인·저장 확인)이나 화면을 읽는 사이에 보았거나, 캡처 쪽이 먼저 보았다.
 /// Tick 이 다시 돌 때 곡 정보가 비었을 때처럼 판정·동명곡·저장한 판을 처음부터 본다(ResetRecognition 이 지운다). 그 전에는 플레이 등록 키를 받지 않는다(RequestRegistration)</summary>
 bool songEnded;
 /// <summary>곡의 끝을 보았지만 플레이 등록 요청이 열려 있어 아직 끝내지 않은 SCORE 모듈의 판. 요청이 닫힌 뒤 처음 Steam 곡 정보를 읽을 때 끝낸다(SeeSteam)</summary>
 bool scoreEndDue;
 // Steam 곡 정보를 읽을 때마다(Tick, CaptureTick) 부른다. 연결된 Steam 이 곡 정보를 비우거나 곡 감지가 고정한 곡과 다른 곡을 보이면 그 곡은 끝났다.
 // 연결이 안 되거나 연결하는 중(Available 이 거짓)은 끝으로 보지 않는다. 같은 곡 키에서 모듈이 다시 시작을 알린 것(곡 안의 재시작)도 끝이 아니다: 판정과 곡이 그대로다.
 // 어느 흐름이 먼저 보든(곡 정보가 아주 잠깐 비어 한쪽만 보아도) 그 곡의 플레이 등록 요청과 SCORE 모듈의 판에도 전한다. 캡처 쪽(CaptureTick)이 제가 읽은 곡 정보로 하는 일과 같다:
 // 열린 요청은 그때까지 받은 화면으로 마친다(ContextLeft. 취소가 아니다). 모듈의 판은 요청이 열려 있으면 그것이 닫힌 뒤에 끝낸다(요청의 판을 바꾸지 않는다).
 // 그래서 같은 곡 키로 돌아와도 다음 판의 화면이 앞 판의 요청에 들어가지 않고, 다음 판은 새 번호로 시작한다.
 // 모듈의 판은 곡 감지가 고정한 곡이 아니라 모듈이 지금 보는 판의 곡 키(PlayKey)와 견준다: 곡 정보가 비거나 그와 다른 곡이 보이면 끝내고, 같은 곡이 이어 보이면 그대로 둔다.
 // 곡 감지가 쉬는 동안 모듈이 다음 판 B 를 보다가 곡 감지만 다른 곡 C 를 보고 B 로 돌아와도 새 판으로 시작한다(앞 B 의 근거를 뒤 B 에 쓰지 않는다).
 void SeeSteam(SteamSnapshot snapshot)
 {
  if(scoreEndDue&&!scoreLink.RequestOpen){scoreEndDue=false;scoreLink.EndPlay("곡 정보 없음");}
  if(!snapshot.Available)return;
  if(activeRegistration is {} request&&snapshot.Chart?.Key!=request.SteamKey)scoreLink.ContextLeft();
  if(scoreLink.PlayKey is {} playing&&snapshot.Chart?.Key!=playing){if(scoreLink.RequestOpen)scoreEndDue=true;else scoreLink.EndPlay(snapshot.Chart==null?"곡 정보 없음":"다른 곡");}
  bool ended=steamChart!=null&&snapshot.Chart?.Key!=steamChart.Key;
  if(ended){songEnded=true;ClosePlay();}
 }
 /// <summary>저장하려는 확인이 이미 끝난 판(곡 정보가 비거나 바뀐 뒤)의 리절트 점수인가. 그러면 저장 표시(Saved)는 그 판에만 남기고,
 /// 곡 감지의 '다음 곡을 기다림'(registeredSteamKey)은 걸지 않는다: 곡 감지는 이미 그 판을 지나 같은 곡 키의 다음 판을 보고 있을 수 있다
 /// (모듈의 판 번호가 늘 0 이면 그 판까지 막힌다).
 /// 동명곡 소리 수집(audio)도 그대로 둔다: 곡 감지가 이미 보고 있는 다음 곡의 것이다. 끝난 판의 것이 남아 있었다면 곡 감지가 곡의 끝을 처리하며 지운다
 /// (ResetRecognition)</summary>
 bool PendingPlayEnded(CapturedRecord pending)=>resultPending is {} held&&ReferenceEquals(held.Record,pending)&&!held.Play.Open;
 /// <summary>감지를 멈추거나 새로 감지하거나 기어·게임 창을 바꿨다: 판 구분을 처음부터 한다</summary>
 void ForgetPlay(){EndResult();EndBan("감지 초기화");lockedPlay=null;}
 // 직전 판을 후보에서 뺀다: 다른 판의 플레이 SCORE 자리가 고정됐다(자리를 찾기 시작한 것만으로는 빼지 않는다).
 // 번호가 0 인 판은 아직 열린 동안에만 같은 곡의 고정을 제 판으로 본다. 끝난 뒤(Open 이 꺼진 뒤)에 같은 곡·버튼·패턴의 자리가 고정되면 다음 판이다.
 void DropPassedPlay()
 {
  if(lockedPlay is not {} p||!ScoreLocated||scoreLink.PlayKey is not string key)return;
  if(key==p.SteamKey&&(p.PlaySerial==scoreLink.PlaySerial||p.PlaySerial==0&&p.Open))return;
  lockedPlay=null;
 }
 /// <summary>저장 확인에서 저장했다: 그 판을 저장한 판으로 적는다(리절트 키로도 플레이 등록 키로도 다시 저장하지 않는다)</summary>
 void MarkPlaySaved(CapturedRecord saved)
 {
  if(resultPending is {} held&&ReferenceEquals(held.Record,saved))held.Play.Saved=true;
  if(lockedPlay is {} p&&saved.SteamKey!=null&&p.SteamKey==saved.SteamKey&&(p.PlaySerial==pendingPlaySerial||p.PlaySerial==0&&p.Open))p.Saved=true;
  resultPending=null;
 }
 /// <summary>플레이 등록 키를 받기 전에: 리절트 점수로 저장했거나 저장 확인을 열었던 판은 플레이 SCORE 로 다시 등록하지 않는다</summary>
 void EnsureScoreRegistrable()
 {
  if(session.Locked==null||lockedPlay is not {Open:true} p||steamChart?.Key!=p.SteamKey||p.PlaySerial!=0&&p.PlaySerial!=scoreLink.PlaySerial)return;
  if(p.Saved)throw new Exception(ResultSaved);
  if(p.ResultTaken)throw new Exception(ResultTaken);
 }

 // ── 요청 ──
 void RequestResult()
 {
  if(activeResult!=null||activeRegistration!=null||session.Pending!=null)return;
  if(!session.Running||lockedPlay is not {} play)throw new Exception(NoResultPlay);
  if(play.Saved)throw new Exception(ResultSaved);
  try{resultDigits??=ResultDigits.Load();}
  catch(Exception e){if(resultErrorLogged!=e.Message){resultErrorLogged=e.Message;scoreLog.Write("result-unavailable",new{message=e.Message});}throw new Exception(NoResultDigits);}
  var request=new ResultRequest{Epoch=epoch,Play=play,ProfileId=store.Active.Id,PressedAt=Stopwatch.GetTimestamp(),PressedUtc=DateTime.UtcNow,
   Side=ScoreGear==GearPosition.Right?ResultSide.Right:ResultSide.Left};
  activeResult=request;
  scoreAdvice.Text="";scoreAdviceKey=null;
  ShowResultState(request,"checking");
 }
 // 리절트 점수를 기다리는 중에 플레이 등록 키를 눌렀다: 리절트 요청을 끝내고 그때까지 이어 온 플레이 SCORE 로 등록한다.
 // 플레이 등록을 시작할 수 없으면(곡 정보와 판정이 고정돼 있지 않다 등) 그 까닭을 알리고 리절트 요청은 그대로 둔다
 void SwitchToScore()
 {
  var held=activeResult!;var shown=analysisState;
  activeResult=null;
  try{EnsureScoreRegistrable();RequestRegistration();}
  catch{if(activeRegistration==null){activeResult=held;analysisState=shown;}throw;}
  held.Cancellation.Dispose();LogResult(held,"Switched",null,ResultKind.None);
 }
 bool ResultCurrent(ResultRequest request)=>!IsDisposed&&!Disposing&&session.Running&&request.ProfileId==store.Active.Id&&request.Epoch==epoch;
 // 오버레이에는 플레이 등록과 같은 모양으로 보낸다(곡·버튼·난이도·판정과 취소 키)
 void ShowResultState(ResultRequest request,string stage,string? reason=null)
 {
  var chart=request.Play.Chart;
  analysisState=new{stage,reason,song=OverlayText.Title(catalog,catalog.Songs.Single(s=>s.Id==chart.SongId)),button=chart.Button,
   pattern=chart.Pattern,judge=chart.Judge,cancel=Hotkeys.Format(hotkeys.Items[3])};
  status.Text=stage=="checking"?ResultChecking:(reason??ResultUnread)+".";
  RefreshState();
 }
 /// <summary>리절트 요청을 버린다(사용자의 취소, 플레이 등록 키, 감지 중지). 뒤늦게 온 판독은 요청이 달라 반영되지 않는다</summary>
 void EndResult()
 {
  var request=activeResult;if(request==null)return;
  activeResult=null;analysisState=null;
  if(request.Failed){try{request.Cancellation.Cancel();}catch(ObjectDisposedException){}}   // 실패 안내가 떠 있었다: 그 기다림을 끊는다(치우는 것은 FailResult 의 끝에서)
  else{request.Cancellation.Dispose();LogResult(request,"Ended",null,ResultKind.None);}
 }
 void LogResult(ResultRequest request,string state,int? score,ResultKind kind)
 {
  try{scoreLog.Write("result",new{state,score,kind=kind.ToString(),seconds=Math.Round(Stopwatch.GetElapsedTime(request.PressedAt).TotalSeconds,2),frames=request.Frames,seen=request.Seen,
   side=request.Side.ToString(),serial=request.Play.PlaySerial,open=request.Play.Open});}catch{}
  // 진단 그림을 켰으면 요청이 끝난 순간의 게임 화면을 남긴다(리절트 요청의 폴더는 번호가 0000 이다)
  if(scoreImagesOption.Checked&&state is "Accepted" or "Unread"&&latestFrame!=null)
   try{string folder=ScoreImageLog.RequestFolder(DateTime.Now,0);scoreImages.SaveScreen(folder,(Bitmap)latestFrame.Clone());scoreLog.Write("images",new{request=0,folder});}catch{}
 }
 // 0.1초마다(CaptureTick 의 처음). 화면이 안 들어와도 기한은 지나간다
 void PollResult()
 {
  if(activeResult is not {Failed:false} request)return;
  if(!ResultCurrent(request)){EndResult();RefreshState();return;}
  // 요청의 판이 후보에서 빠졌거나(다음 판의 SCORE 자리가 고정됐다) 기한이 지났다
  if(!ReferenceEquals(lockedPlay,request.Play)||Stopwatch.GetElapsedTime(request.PressedAt).TotalSeconds>=ResultWait)FailResult(request);
 }
 // 캡처한 화면 한 장을 읽는다. 화면의 바이트는 여기서(화면 스레드에서) 복사하고, 읽는 것은 다른 스레드에서 한다. 앞의 것을 읽는 중이면 이 장은 건너뛴다
 async void OfferResult(ResultRequest request,Bitmap frame,long at)
 {
  if(resultBusy||request.Failed||at<request.PressedAt||resultDigits is not {} bank)return;
  if(frame.Width!=ResultScreen.Width||frame.Height!=ResultScreen.Height)return;
  var pixels=resultPixels??=new byte[ResultScreen.Width*ResultScreen.Height*4];
  var data=frame.LockBits(new Rectangle(0,0,frame.Width,frame.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
  try{int stride=frame.Width*4;for(int y=0;y<frame.Height;y++)Marshal.Copy(data.Scan0+y*data.Stride,pixels,y*stride,stride);}
  finally{frame.UnlockBits(data);}
  resultBusy=true;var side=request.Side;
  try{
   var sight=await Task.Run(()=>ResultScreen.Read(pixels,side,bank));
   if(!IsDisposed&&!Disposing)OnResultSight(request,at,sight);
  }catch(Exception e){if(resultErrorLogged!=e.Message){resultErrorLogged=e.Message;try{scoreLog.Write("result-error",new{message=e.Message});}catch{}}}
  finally{resultBusy=false;}
 }
 void OnResultSight(ResultRequest request,long at,ResultSight sight)
 {
  if(!ReferenceEquals(activeResult,request)||request.Failed)return;   // 취소됐거나 이미 끝난 요청이다
  if(!ResultCurrent(request)){EndResult();RefreshState();return;}
  // 판독이 끝난 사이에 다음 판의 SCORE 자리가 고정됐으면 이 판은 후보에서 빠졌다. 0.1초 타이머(PollResult)를 기다리지 않고 여기서도 본다.
  DropPassedPlay();if(!ReferenceEquals(lockedPlay,request.Play)){FailResult(request);return;}
  request.Frames++;if(sight.Value!=null)request.Seen++;
  if(request.Watch.Offer(at/(double)Stopwatch.Frequency,sight) is not {} final)return;
  // 최종값이 정해졌다: 리절트 값으로 저장 확인을 연다. 이 판은 이제 플레이 등록 키로 등록하지 않는다
  var play=request.Play;
  try{
   bool propagate=!(play.Mode=="LADDERMATCH"&&play.Source==RateSource.Hud);
   var pending=session.Begin(request.ProfileId,request.PressedUtc,measuredAccuracy:ScoreValue.Rate(final.Value),rawScore:final.Value,
    propagateNormal:propagate,chart:play.Chart,steamKey:play.SteamKey);
   pendingPlaySerial=play.PlaySerial;resultPending=(pending,play);play.ResultTaken=true;
   activeResult=null;analysisState=null;request.Cancellation.Dispose();
   LogResult(request,"Accepted",final.Value,final.Kind);
   ShowPendingConfirmation(pending);
  }catch(Exception e){FailResult(request);status.Text=status.Text.TrimEnd('.')+" · "+e.Message;}
 }
 // 최종값을 정하지 못했다: 오버레이에 짧은 사유를 3초 보이고, 프로그램에는 사유와 다음 행동을 다음 요청이나 다음 곡까지 남긴다(플레이 등록의 실패와 같은 모양)
 async void FailResult(ResultRequest request)
 {
  try{
   request.Failed=true;
   LogResult(request,"Unread",null,ResultKind.None);
   scoreAdvice.Text=$"등록 실패: {ResultUnread}. {ResultAdvice}";scoreAdviceKey=request.Play.SteamKey;
   ShowResultState(request,"failure",ResultUnread);
   await Task.Delay(3000,request.Cancellation.Token);
  }catch(OperationCanceledException){}
  catch(ObjectDisposedException){}
  finally{
   if(ReferenceEquals(activeResult,request)){activeResult=null;analysisState=null;}
   request.Cancellation.Dispose();
   if(!IsDisposed&&!Disposing)RefreshState();
  }
 }

 // ── 리절트 등록 키 ──
 // 다섯 동작의 키(hotkeys.json)와 따로 설정 파일(preferences.json 의 ResultKey)에 둔다: 다섯의 파일은 이 기능이 없는 버전도 읽는다.
 // 고른 적이 없으면(null) 기본 Ctrl+F7 을 쓰고, 그 조합이 다섯 동작이나 다른 프로그램과 겹치면 이번 실행에서는 '지정 안 함'으로 두고 단축키 설정에 까닭을 보인다(다섯은 그대로다).
 // 사용자가 '지정 안 함'을 고르면 키가 None 인 값으로 적는다
 // 밴 점수표의 키(preferences.json 의 BanKey)도 같은 모양이다. 기본 Ctrl+F6. 켜고 끄는 설정은 없다: 조합이 있으면 언제나 Windows 에 등록한다(쓰지 않으려면 '지정 안 함'. MainForm.Ban.cs)
 Hotkey? resultKeyChoice,banKeyChoice;
 static readonly Hotkey ResultKeyOff=new(Hotkeys.ResultName,Keys.None,0),BanKeyOff=new(Hotkeys.BanName,Keys.None,0);
 Hotkey? ResultKeyWanted(Hotkey? choice)=>choice==null?Hotkeys.ResultDefault():choice.Key==Keys.None?null:choice;
 Hotkey? BanKeyWanted(Hotkey? choice)=>choice==null?Hotkeys.BanDefault():choice.Key==Keys.None?null:choice;
 static bool SameKey(Hotkey? a,Hotkey? b)=>a?.Key==b?.Key&&a?.Modifiers==b?.Modifiers;
 void OpenHotkeys()
 {
  HotkeyDialog? dialog=null;var shown=hotkeys.Result;var shownBan=hotkeys.Ban;
  using var opened=dialog=new HotkeyDialog(hotkeys.Items.Count==5?hotkeys.Items:Hotkeys.Defaults(),value=>ApplyAllHotkeys(value,dialog!.ResultValue,shown,dialog.BanValue,shownBan),shown,hotkeys.ResultOff,shownBan,hotkeys.BanOff);
  opened.ShowDialog(this);
 }
 // 단축키 설정 창의 '적용': Windows 에 등록하고 설정 파일에 적는다. 둘 다 돼야 적용된 것이다. 못 했으면 예전 조합으로 되돌리고 그 까닭을 돌려준다(창이 닫히지 않고 그 글을 보인다).
 // 리절트 등록의 줄을 바꾸지 않았으면(shown 과 같으면) 고른 것으로 치지 않는다: 겹쳐서 '지정 안 함'으로 보이던 것을 사용자가 끈 것으로 적지 않는다. 밴 점수표의 줄(ban, shownBan)도 같다
 Exception? ApplyAllHotkeys(List<Hotkey> value,Hotkey? result,Hotkey? shown,Hotkey? ban,Hotkey? shownBan)
 {
  var before=hotkeys.Items.ToList();var beforeChoice=resultKeyChoice;var beforeBan=banKeyChoice;
  bool touched=!SameKey(result,shown);var choice=touched?result??ResultKeyOff:resultKeyChoice;
  bool banTouched=!SameKey(ban,shownBan);var banChoice=banTouched?ban??BanKeyOff:banKeyChoice;
  void Restore(){resultKeyChoice=beforeChoice;banKeyChoice=beforeBan;hotkeys.SetBan(null);hotkeys.SetResult(null);try{if(before.Count==5)hotkeys.Set(before);}catch{}hotkeys.SetResult(ResultKeyWanted(beforeChoice));hotkeys.SetBan(BanKeyWanted(beforeBan));}
  hotkeys.SetBan(null);hotkeys.SetResult(null);   // 다섯 동작이 이 조합들을 가져갈 수 있게 먼저 푼다
  try{hotkeys.Set(value);}catch(Exception e){hotkeys.SetResult(ResultKeyWanted(beforeChoice));hotkeys.SetBan(BanKeyWanted(beforeBan));return e;}
  hotkeys.SetResult(ResultKeyWanted(choice));
  if(touched&&result!=null&&hotkeys.Result==null){string why=hotkeys.ResultOff??"";Restore();return new HotkeyTaken(5,why);}   // 고른 조합을 Windows 가 받아 주지 않았다
  hotkeys.SetBan(BanKeyWanted(banChoice));
  if(banTouched&&ban!=null&&hotkeys.Ban==null){string why=hotkeys.BanOff??"";Restore();return new HotkeyTaken(6,why);}
  try
  {
   if(touched||banTouched){resultKeyChoice=choice;banKeyChoice=banChoice;SaveOptions();}
   File.WriteAllText(hotkeysPath,JsonSerializer.Serialize(value));return null;
  }
  catch(Exception e)
  {
   Restore();if(touched||banTouched)try{SaveOptions();}catch{}
   return new Exception("단축키 설정 파일을 저장하지 못해 적용하지 않았습니다. 단축키는 바꾸기 전 그대로입니다. ("+e.Message+")");
  }
 }
}

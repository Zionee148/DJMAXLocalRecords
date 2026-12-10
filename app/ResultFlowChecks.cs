using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using DjmaxScore;
namespace LadderRecords;
// 리절트 등록(v1.3.0)의 키가 저장 확인까지 이어지는지, 플레이 등록 키와 어떻게 맞물리는지 본다(--result-flow-check. 몇 초면 끝나고 60초가 지나면 시간 초과).
// 단축키는 Windows 가 창에 보내는 메시지(WM_HOTKEY)를 검사가 직접 보낸다. 리절트 화면을 읽은 결과(ResultSight)는 검사가 만들어 넣는다:
// 화면에서 수를 읽는 것은 영상 시험(tools\result_test.py)이 보고, 여기서는 읽은 뒤의 흐름을 본다.
//
// 보는 것:
//   1. 확정된 판이 없으면 '등록할 패턴이 없습니다'
//   2. 리절트 키 → 점수 확인 중 → 올라가는 값은 넘기고, 같은 값이 이어지면 그 값으로 저장 확인이 하나 열린다(뒤늦은 판독은 그 확인을 바꾸지 않는다)
//   3. 그 확인을 취소하면 플레이 등록 키는 그 판을 받지 않는다. 리절트 키로는 다시 열린다(여기서는 키와 같은 주 화면의 '리절트 등록' 단추를 누른다)
//   4. 저장하면 기록에 쓰이고, 그 판은 어느 키로도 다시 저장되지 않는다
//   5. 리절트 키 직후 플레이 등록 키: 리절트 요청이 끝나고 플레이 등록이 시작된다. 뒤늦은 리절트 판독은 확인창을 열지도 바꾸지도 않는다
//   6. 기한이 지나면 리절트 요청만 끝난다(후보 없음). 실패 안내(3초)가 떠 있는 동안에도 플레이 등록 키·리절트 키와 두 단추가 든다.
//      걷힌 안내의 기다림이 끝나도 새로 시작한 것을 건드리지 않는다. 그대로 두면 안내는 스스로 걷힌다
//   7. 점수 확인 중에 저장 취소 키를 누르면 리절트 요청이 취소된다
//   8. 직전에 확정된 판: 곡 정보가 사라진 뒤에도 대상이다. 다음 판의 SCORE 자리를 찾기 시작한 것만으로는 남고, 자리가 고정되면 빠진다.
//      자리의 고정과 리절트 판독이 두 순서로 올 때: 판독이 정해지기 전에 고정이 오면(0.1초 타이머를 거치지 않아도) 저장 확인을 열지 않고,
//      저장 확인이 먼저 열렸으면 고정이 와도 그 확인은 그대로다(저장하면 직전 판의 패턴에 쓰인다).
//      같은 곡·버튼·패턴을 이어서 할 때: 곡 정보가 빈 뒤에 늦게 온 판독이 판 번호를 지우지 않고, 끝난 판(번호 0 포함)은 다음 판 자리가 고정되면 빠진다
//      곡 감지 흐름(Tick)이 쉬는 동안의 판 전환(판정 확정부터 실제 Tick 으로 돌린다):
//      저장 확인을 열어 둔 채 곡 정보가 비었다가 같은 곡 키의 다음 판이 시작돼도 확인은 그 판으로 저장(또는 취소)되고, 곡 감지가 다시 돌기 전에는 플레이 등록 키가 들지 않으며,
//      다음 판은 판정을 처음부터 확인하고 저장 표시를 물려받지 않는다(번호 0 인 판, 번호가 있는 판, 모듈의 판 번호가 0 일 때).
//      점수 확인 중에 곡 정보가 비거나, 저장 확인 중에 다른 곡을 거쳐 돌아오거나, 화면을 읽는 사이 저장 확인이 열리고 다음 판 자리가 고정돼도 끝난 판을 다음 판에 쓰지 않는다.
//      다음 판의 자리 고정은 알림이 온 자리에서 직전 판을 뺀다.
//      모듈의 판 번호가 0 일 때 곡 감지가 먼저 곡의 끝을 처리한 뒤 리절트 키로 직전 판을 저장해도 같은 곡 키의 다음 판은 '다음 곡을 기다림'에 막히지 않는다
//      (플레이 등록 요청이 열린 동안 곡 감지만 곡 경계를 보는 경우는 실제 모듈이 있어야 해서 등록 분기 재생 시험의 boundary-during-request 가 본다).
//      그렇게 저장해도 곡 감지가 이미 보고 있는 다음 곡(동명곡)의 소리 수집은 이어 간다
//      (저장 확인 중 곡 감지만 다른 곡을 거쳐 돌아올 때 모듈의 판이 새로 시작되는 것은 등록 분기 재생 시험의 other-song-during-pending 이 본다)
//   9. 새로 감지하기는 판을 잊는다
//  10. 리절트 키의 지정: 다섯 동작과 겹치면 그 키만 지정하지 않고 까닭을 남긴다(다섯은 그대로). 겹침이 풀리면 돌아온다. 단축키 설정의 '적용'이 설정 파일에 적는 것
// 보지 않는 것: 화면에서 수를 읽는 것(곡 감지가 읽은 판정도 검사가 넣는다), 실제 키 입력, 캡처 흐름(CaptureTick. 그것이 곡 정보로 하는 일은 검사가 같은 함수를 부른다).
// 8 의 끝(곡 감지가 쉬는 동안의 판 전환) 말고는 곡 감지 흐름(Tick)이 판을 확정하는 것도 검사가 그 자리의 함수를 직접 부른다.
//
// 자료: 필요 없다. 기록과 설정은 실행 파일 옆의 test-data 아래 임시 폴더에 쓴다(‘UserData’는 건드리지 않는다).
// 결과: result-flow-validation.json (passed, steps, 실패하면 failed_step 과 error)
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041")]
static class ResultFlowChecks
{
 [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
 const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
 const int Port=18771,Final=987117,Played=991234;
 const int Register=102,Restart=103,Yes=104,No=105,Start=106,Result=107;   // 단축키의 등록 번호(주 화면의 Action 번호 + 100)
 const string Checking="점수를 확인하고 있습니다…";
 // 시험용 키: 기본 키와 겹치지 않게 다섯 동작은 Ctrl+Alt+Shift+F1~F5, 리절트 등록은 Ctrl+Alt+Shift+F6
 static readonly List<Hotkey> KeysForTest=Enumerable.Range(0,5).Select(i=>new Hotkey(Hotkeys.Defaults()[i].Name,Keys.F1+i,7)).ToList();
 static readonly Hotkey ResultKeyForTest=new(Hotkeys.ResultName,Keys.F6,7);
 class Probe:MainForm
 {
  internal SteamChart? Chart;internal Func<Task<ScreenReading>>? Screen;
  public Probe(Catalog catalog,string preferences):base(catalog,Port,true,preferences,KeysForTest){}
  protected override SteamSnapshot ReadSteamSnapshot()=>new(true,Chart,"시험용 곡 정보");
  // 곡 감지 흐름(Tick)이 읽은 게임 화면: 검사가 넣는다(없으면 판정 표시가 없는 빈 화면)
  protected override Task<ScreenReading> ReadDetection(string mode)=>Screen?.Invoke()??Task.FromResult(new ScreenReading(null,null,"시험: 빈 화면"));
 }
 sealed class StepFailed:Exception{public string Step{get;}public StepFailed(string step,string message):base($"{step}: {message}"){Step=step;}}

 public static void Run(Catalog catalog)
 {
  string folder=Path.Combine(AppContext.BaseDirectory,"test-data",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  string resultPath=Path.Combine(AppContext.BaseDirectory,"result-flow-validation.json");File.Delete(resultPath);
  string beside=UserFiles.At("records.json"),besideKeys=UserFiles.At("hotkeys.json"),preferences=Path.Combine(folder,"preferences.json"),keysFile=Path.Combine(folder,"hotkeys.json");
  DateTime? Stamp(string path)=>File.Exists(path)?File.GetLastWriteTimeUtc(path):null;
  DateTime? besideAt=Stamp(beside),besideKeysAt=Stamp(besideKeys);
  using var app=CheckPorts.Open(Port,()=>new Probe(catalog,preferences));
  T Field<T>(string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(app)!;
  object? Peek(string name)=>typeof(MainForm).GetField(name,Flags)!.GetValue(app);
  void Put(string name,object? value)=>typeof(MainForm).GetField(name,Flags)!.SetValue(app,value);
  object? Call(string name,params object?[] values)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(app,values);
  var store=new RecordStore(Path.Combine(folder,"records.json"));Put("store",store);Call("RefreshProfiles");
  Put("hotkeysPath",keysFile);   // 단축키 설정의 '적용'이 쓰는 파일도 임시 폴더로 돌린다
  var session=Field<Session>("session");var status=Field<Label>("status");var advice=Field<Label>("scoreAdvice");var link=Field<ScoreLink>("scoreLink");var bindings=Field<Hotkeys>("hotkeys");
  string song=catalog.Songs.Single(s=>s.Name=="Fundamental").Id;
  var steamA=new SteamChart("FREESTYLE","Fundamental",8,"SC");var chartA=new Selection(song,8,"SC","노말",0);
  var steamB=new SteamChart("FREESTYLE","Fundamental",8,"MAXIMUM");var chartB=new Selection(song,8,"MAXIMUM","노말",0);
  var steps=new List<string>();string current="준비";Exception? error=null;bool done=false;
  int Registered()=>((System.Collections.ICollection)typeof(Hotkeys).GetField("registered",Flags)!.GetValue(bindings)!).Count;
  // 앱이 스스로 화면을 읽으러 가지 않게 한다(HotkeyFlowChecks 와 같다): 게임 창 고르기를 비우고, 곡 감지가 "읽는 중"이라고 여기게 하고, 두 타이머를 세운다
  void HoldDetection(){Field<ComboBox>("windows").SelectedIndex=-1;Put("busy",true);Field<System.Windows.Forms.Timer>("timer").Stop();Field<System.Windows.Forms.Timer>("captureTimer").Stop();}
  async Task Until(Func<bool> reached,string what,int limit=10000)
  {
   var watch=Stopwatch.StartNew();
   while(true){
    if(reached())return;
    if(watch.ElapsedMilliseconds>limit)throw new StepFailed(current,$"{limit/1000}초 안에 일어나지 않음: {what} (상태 글: {status.Text})");
    await Task.Delay(30);HoldDetection();
   }
  }
  void Fail(string message)=>throw new StepFailed(current,$"{message} (상태 글: {status.Text})");
  void Pass(string what){steps.Add("PASS: "+what);}
  void Press(int id)=>SendMessage(app.Handle,0x0312,(IntPtr)id,IntPtr.Zero);   // 앱이 처리하고 나서 돌아온다
  // 곡 감지 흐름이 곡과 판정을 확정했을 때 하는 일: 곡을 고정하고, SCORE 모듈의 판을 열고, 확정된 판을 적는다
  void Lock(SteamChart steam,Selection chart){app.Chart=steam;session.Next();session.Detect(chart);Put("steamChart",steam);link.EnsurePlay(steam.Key,GearPosition.Left,"리절트 흐름 시험");Call("NotePlay",chart,steam);Call("RefreshState");}
  object? Play()=>Peek("lockedPlay");object? Request()=>Peek("activeResult");object? Analysis()=>Peek("activeRegistration");
  bool Flag(object owner,string name)=>(bool)owner.GetType().GetField(name)!.GetValue(owner)!;
  int Serial(object play)=>(int)play.GetType().GetField("PlaySerial")!.GetValue(play)!;
  // 키를 누른 시각을 기한(ResultWait)보다 앞으로 돌린다. 다음 PollResult 가 실패로 끝낸다
  void Expire(object request)=>request.GetType().GetField("PressedAt")!.SetValue(request,Stopwatch.GetTimestamp()-(long)((MainForm.ResultWait+1)*Stopwatch.Frequency));
  // 다음 판의 SCORE 자리가 고정됐다(모듈이 알려 온 것처럼 넣는다. 0.1초 타이머는 돌지 않는다)
  void Locate()=>typeof(ScoreLink).GetProperty("Location")!.SetValue(link,new LocationUpdate(0,LocationState.Locked,0,0,null,null,0));
  // 모듈의 알림이 주 화면에 전해진다(ScoreLink.Changed). Locate 만으로는 알리지 않는다: 0.1초 타이머나 판독이 끝난 때의 검사를 따로 보려고
  void Notify()=>((Action?)typeof(ScoreLink).GetField("Changed",Flags)!.GetValue(link))?.Invoke();
  // 걷힌 실패 안내의 기다림(FailResult)이 끝나며 할 일을 마치게 둔다. 플레이 등록을 시작한 뒤에는 쓰지 않는다(시험의 모듈은 자리가 없어 곧 실패로 답한다)
  async Task Settle(){await Task.Delay(150);HoldDetection();}
  // 곡 감지 흐름(Tick)을 한 번 돌린다. 곡 정보는 app.Chart, 읽은 게임 화면은 app.Screen 이다(점수 확인·저장 확인 중에는 곡 정보만 읽고 쉰다)
  async Task TickOnce(){Put("busy",false);await (Task)Call("Tick")!;HoldDetection();}
  // 검사가 만든 판독 한 장. 시각은 앞 장에서 seconds 만큼 뒤다
  long clock=Stopwatch.GetTimestamp();
  void Sight(object request,int? value,double seconds=.1,ResultKind kind=ResultKind.Freestyle)
  {
   clock+=(long)(seconds*Stopwatch.Frequency);
   Call("OnResultSight",request,clock,new ResultSight(value==null?ResultKind.None:kind,value,value==null?"none":"ok"));
  }
  // 결과창이 뜨는 모습: 아직 없음 → 올라가는 값 둘 → 최종값이 이어짐. 두 장까지는 정해지지 않고 셋째 장(0.2초 벌어짐)에서 정해져야 한다
  void Rise(object request,int value,bool expectAccepted)
  {
   var before=session.Pending;
   Sight(request,null);Sight(request,412345);Sight(request,value-70000);Sight(request,value);Sight(request,value);
   if(!ReferenceEquals(session.Pending,before))Fail("최종값이 두 장 만에 정해짐");
   Sight(request,value);
   if(expectAccepted==ReferenceEquals(session.Pending,before))Fail(expectAccepted?"같은 값이 세 장 이어졌는데 저장 확인이 열리지 않음":"끝난 요청의 판독이 저장 확인을 열거나 바꿈");
  }
  void Answer(SteamChart steam,int score)
  {
   Call("OnScoreAnswer",Analysis()!,new ScoreAnswer(1,link.PlaySerial,steam.Key,new RegistrationResult(1,1,RegistrationStatus.Accepted,"",score,score,null,null,0,0,0),0,0));
   link.CancelRequest();   // 모듈에 열려 있던 요청은 닫는다. 모듈이 뒤늦게 내는 답은 요청이 달라 버려진다
  }
  void Save(bool passed,string? failedStep=null,string? message=null)=>File.WriteAllText(resultPath,JsonSerializer.Serialize(new{passed,steps,failed_step=failedStep,error=message},
   new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));

  async Task Flow()
  {
   current="준비";
   if(Registered()!=5)throw new CheckUnavailableException($"시험용 전역 단축키(Ctrl+Alt+Shift+F1~F5) 다섯 개를 Windows 에 등록하지 못했다(등록된 것 {Registered()}개). 다른 프로그램이 그 키를 쓰고 있거나 단축키 검사가 이미 돌고 있다.");
   if(!ReferenceEquals(Field<RecordStore>("store"),store))Fail("전제가 어긋남: 주 화면이 임시 기록 파일을 써야 한다");
   if(bindings.Result!=null)Fail("전제가 어긋남: 시험용 키로 띄운 주 화면은 리절트 등록의 기본 키(Ctrl+F7)를 Windows 에 등록하지 않아야 한다");
   HoldDetection();
   Press(Start);await Until(()=>session.Running,"감지가 시작됨");HoldDetection();

   current="1. 확정된 판 없음";Press(Result);
   if(Request()!=null||session.Pending!=null||status.Text!=MainForm.NoResultPlay)Fail("확정된 판이 없는데 리절트 요청이 열렸거나 안내가 다름");
   Pass("확정된 판이 없으면 리절트 키는 '등록할 패턴이 없습니다'로 끝남");

   current="2. 리절트 키 → 저장 확인";Lock(steamA,chartA);Press(Result);
   var first=Request();
   if(first==null||status.Text!=MainForm.ResultChecking||Peek("analysisState")==null||session.Pending!=null)Fail("리절트 키를 눌렀는데 요청이 열리지 않았거나 점수 확인 중이 아님");
   Press(Result);
   if(!ReferenceEquals(Request(),first)||session.Pending!=null)Fail("점수 확인 중에 리절트 키를 또 눌렀더니 요청이 바뀜");
   Rise(first!,Final,true);
   if(session.Pending is not {RawScore:Final,Accuracy:98.71m}||session.Pending.Chart.Key!=chartA.Key||Request()!=null||Analysis()!=null||status.Text!="저장 확인 대기"||!Flag(Play()!,"ResultTaken"))
    Fail($"리절트 값의 후보가 다름: {session.Pending}");
   var opened=session.Pending;
   Sight(first!,555555);Sight(first!,555555);Sight(first!,555555);
   if(!ReferenceEquals(session.Pending,opened))Fail("저장 확인이 열린 뒤의 판독이 후보를 바꿈");
   Pass("리절트 키로 점수 확인 중이 되고, 올라가는 값은 넘기고 같은 값(987,117)이 세 장 이어지자 그 값으로 저장 확인이 하나 열림");

   current="3. 확인을 취소한 뒤";long revision=store.Revision;Press(No);
   await Until(()=>session.Pending==null,"후보가 취소됨");
   if(store.Get(chartA)!=null||store.Revision!=revision)Fail("취소했는데 기록이 생김");
   Press(Register);
   if(Analysis()!=null||session.Pending!=null||status.Text!=MainForm.ResultTaken)Fail("리절트 값으로 확인을 열었던 판을 플레이 등록 키가 받음");
   var resultButton=Field<Button>("resultButton");   // 주 화면의 '리절트 등록' 단추: 리절트 키와 같은 일을 한다
   if(!resultButton.Enabled||!resultButton.Visible)Fail("주 화면의 '리절트 등록' 단추를 누를 수 없음");
   resultButton.PerformClick();var again=Request();
   if(again==null||ReferenceEquals(again,first))Fail("취소한 뒤 주 화면의 '리절트 등록' 단추로 요청이 다시 열리지 않음");
   Rise(again!,Final,true);
   Pass("확인을 취소하면 플레이 등록 키는 그 판을 받지 않고(안내), 주 화면의 '리절트 등록' 단추(리절트 키와 같다)로는 다시 후보가 나옴");

   current="4. 저장";Press(Yes);
   await Until(()=>session.Pending==null,"저장 확인이 끝남");
   if(store.Get(chartA) is not {Value:Final,Accuracy:98.71m,PlayCount:1})Fail($"저장된 기록이 다름: {store.Get(chartA)}");
   if(new RecordStore(Path.Combine(folder,"records.json")).Get(chartA) is not {Value:Final})Fail("기록 파일에 쓰이지 않음");
   if(!Flag(Play()!,"Saved"))Fail("저장한 판이 저장한 판으로 적히지 않음");
   Press(Result);
   if(Request()!=null||session.Pending!=null||status.Text!=MainForm.ResultSaved)Fail("저장한 판에 리절트 키가 다시 듦");
   Lock(steamA,chartA);Press(Register);   // 곡 정보가 그대로라 곡 감지가 같은 판을 다시 고정한 때
   if(Analysis()!=null||session.Pending!=null||status.Text!=MainForm.ResultSaved)Fail("저장한 판을 플레이 등록 키가 받음");
   if(store.Get(chartA) is not {PlayCount:1})Fail("저장한 판이 두 번 저장됨");
   Pass("저장 확인 키로 저장됨(987,117 · 98.71% · 횟수 1, 파일에도 쓰임). 그 판은 리절트 키로도 플레이 등록 키로도 다시 저장되지 않음");

   current="5. 리절트 키 직후 플레이 등록 키";Lock(steamB,chartB);
   if(ReferenceEquals(Play(),null)||Flag(Play()!,"Saved")||Flag(Play()!,"ResultTaken"))Fail("다른 곡을 고정했는데 새 판이 되지 않음");
   Press(Result);var held=Request();
   if(held==null)Fail("리절트 요청이 열리지 않음");
   Press(Register);
   if(Request()!=null||Analysis()==null||status.Text!=Checking)Fail("리절트 점수를 기다리는 중에 플레이 등록 키를 눌렀는데 플레이 등록이 시작되지 않음");
   Rise(held!,Final,false);
   if(session.Pending!=null)Fail("끝난 리절트 요청의 판독으로 저장 확인이 열림");
   Answer(steamB,Played);
   if(session.Pending is not {RawScore:Played}||session.Pending.Chart.Key!=chartB.Key)Fail($"플레이 SCORE 의 후보가 다름: {session.Pending}");
   Rise(held!,Final,false);
   if(Flag(Play()!,"ResultTaken"))Fail("플레이 SCORE 로 등록한 판이 리절트로 확인을 연 판으로 적힘");
   Press(No);await Until(()=>session.Pending==null,"후보가 취소됨");
   Pass("리절트 점수가 정해지기 전에 플레이 등록 키를 누르면 리절트 요청이 끝나고 플레이 SCORE(991,234)로 확인이 하나 열림. 뒤늦은 리절트 판독은 확인을 열지도 바꾸지도 않음");

   current="6. 기한";Press(Result);var late=Request();
   if(late==null)Fail("리절트 요청이 열리지 않음");
   Expire(late!);
   Call("PollResult");
   if(!Flag(late!,"Failed")||session.Pending!=null||status.Text!=MainForm.ResultUnread+"."||!advice.Text.Contains(MainForm.ResultUnread)||!advice.Text.Contains(MainForm.ResultAdvice))Fail($"기한이 지났는데 실패 안내가 아님(안내 글: {advice.Text})");
   Rise(late!,Final,false);
   var registerButton=Field<Button>("registerButton");
   if(!ReferenceEquals(Request(),late)||!registerButton.Enabled||!resultButton.Enabled)Fail("실패 안내가 떠 있는 동안 주 화면의 '등록'·'리절트 등록' 단추를 누를 수 없음");
   Press(Register);   // 실패 안내가 뜬 직후(3초를 기다리지 않는다)
   if(Request()!=null||Analysis()==null||status.Text!=Checking)Fail("기한이 지나 실패 안내가 뜬 직후 플레이 등록 키가 듣지 않음");
   if(session.Pending!=null||Flag(Play()!,"ResultTaken")||Flag(Play()!,"Saved")||store.Get(chartB)!=null)Fail("기한이 지난 요청이 후보나 기록을 남김");
   Press(No);
   if(Analysis()!=null||session.Pending!=null)Fail("분석이 취소되지 않음");
   Press(Result);var lateAgain=Request();
   if(lateAgain==null)Fail("리절트 요청이 열리지 않음");
   Expire(lateAgain!);Call("PollResult");
   if(!Flag(lateAgain!,"Failed"))Fail("기한이 지났는데 실패 안내가 아님");
   Press(Result);var fresh=Request();
   if(fresh==null||ReferenceEquals(fresh,lateAgain)||Flag(fresh,"Failed")||status.Text!=MainForm.ResultChecking)Fail("실패 안내가 뜬 직후 리절트 키가 새 요청을 열지 않음");
   await Settle();
   if(!ReferenceEquals(Request(),fresh)||Flag(fresh!,"Failed"))Fail("걷힌 실패 안내가 새 리절트 요청을 끝냄");
   Expire(fresh!);Call("PollResult");
   if(!registerButton.Enabled||!resultButton.Enabled)Fail("실패 안내가 떠 있는 동안 두 단추를 누를 수 없음");
   await Until(()=>Request()==null,"실패 안내가 스스로 걷힘",6000);
   if(session.Pending!=null||!registerButton.Enabled)Fail("실패 안내가 걷힌 뒤의 상태가 다름");
   Pass($"기한({MainForm.ResultWait:0}초)이 지나면 리절트 요청만 끝남(후보·기록 없음, 실패 안내). 실패 안내가 떠 있는 동안에도 두 단추를 누를 수 있고, "
    +"플레이 등록 키는 바로 플레이 등록을, 리절트 키는 바로 새 요청을 시작함(걷힌 안내가 그것을 끝내지 않음). 그대로 두면 안내는 3초 뒤 걷힘");

   current="7. 점수 확인 중 취소";Press(Result);var dropped=Request();
   if(dropped==null)Fail("리절트 요청이 열리지 않음");
   Press(No);
   if(Request()!=null||Peek("analysisState")!=null||session.Pending!=null||!session.Running)Fail("저장 취소 키로 리절트 요청이 취소되지 않았거나 감지가 멈춤");
   Rise(dropped!,Final,false);
   Pass("점수 확인 중에 저장 취소 키로 리절트 요청이 취소됨(후보 없음, 감지는 계속)");

   current="8. 직전에 확정된 판";app.Chart=null;Put("steamChart",null);session.Next();Call("ClosePlay");Call("RefreshState");   // 곡 정보가 사라졌다(결과 화면으로 넘어갔다)
   if(Play()==null||Flag(Play()!,"Open"))Fail("곡 정보가 사라졌는데 판이 직전 판으로 남지 않음");
   Press(Result);var previous=Request();
   if(previous==null)Fail("곡 정보가 사라진 뒤 리절트 키가 직전 판을 받지 않음");
   Rise(previous!,Final,true);
   if(session.Pending is not {RawScore:Final}||session.Pending.Chart.Key!=chartB.Key)Fail($"직전 판의 후보가 다름: {session.Pending}");
   Press(No);await Until(()=>session.Pending==null,"후보가 취소됨");
   link.EnsurePlay(steamA.Key,GearPosition.Left,"리절트 흐름 시험: 다음 판");Call("DropPassedPlay");
   if(Play()==null)Fail("다음 판의 SCORE 자리를 찾기 시작한 것만으로 직전 판이 후보에서 빠짐");
   // 판독이 정해지기 전에 다음 판의 자리가 고정됐다: 셋째 장이 와도 저장 확인을 열지 않는다(0.1초 타이머를 거치지 않는다)
   Press(Result);var racing=Request();
   if(racing==null)Fail("직전 판에 리절트 요청이 열리지 않음");
   Sight(racing!,null);Sight(racing!,Final);Sight(racing!,Final);
   if(session.Pending!=null||Flag(racing!,"Failed"))Fail("같은 값 두 장 만에 정해졌거나 요청이 끝남");
   Locate();Sight(racing!,Final);
   if(session.Pending!=null||!Flag(racing!,"Failed")||Play()!=null)Fail($"다음 판의 자리가 고정된 뒤의 판독으로 직전 판의 저장 확인이 열렸거나 요청이 끝나지 않음: {session.Pending}");
   Press(Result);
   if(Request()!=null||session.Pending!=null||status.Text!=MainForm.NoResultPlay)Fail("직전 판이 빠진 뒤 리절트 키가 듦");
   // 반대 순서: 저장 확인이 먼저 열렸다. 다음 판의 자리가 고정돼도 그 확인은 그대로이고, 저장하면 직전 판의 패턴에 쓰인다
   Lock(steamB,chartB);Press(Result);var first8=Request();
   if(first8==null)Fail("리절트 요청이 열리지 않음");
   Rise(first8!,Final,true);var kept8=session.Pending;
   link.EnsurePlay(steamA.Key,GearPosition.Left,"리절트 흐름 시험: 다음 판");Locate();Call("DropPassedPlay");
   if(Play()!=null||!ReferenceEquals(session.Pending,kept8))Fail("저장 확인이 열린 뒤 다음 판의 자리가 고정되자 확인이 바뀌었거나 판이 남음");
   Press(Yes);await Until(()=>session.Pending==null,"저장 확인이 끝남");
   if(store.Get(chartB) is not {Value:Final,PlayCount:1})Fail($"먼저 열린 확인의 저장이 직전 판의 패턴에 쓰이지 않음: {store.Get(chartB)}");
   // 같은 곡·버튼·패턴을 이어서 한다. 곡 감지가 화면을 읽는 사이 캡처 쪽이 곡 정보가 빈 것을 먼저 보고 판을 끝냈다:
   // 늦게 온 판독이 그 판의 번호를 지우지 않고, 같은 패턴의 다음 판 자리가 고정되면 빠진다
   Lock(steamB,chartB);var ended=Play();int endedSerial=link.PlaySerial;
   if(ended==null||endedSerial==0||Serial(ended)!=endedSerial)Fail("판이 확정되지 않았거나 판 번호가 붙지 않음");
   link.EndPlay("리절트 흐름 시험: 곡 정보 없음");Call("NotePlay",chartB,steamB);
   if(!ReferenceEquals(Play(),ended)||Serial(ended!)!=endedSerial)Fail($"늦게 온 판독으로 끝난 판의 번호가 바뀜: {(Play() is {} late8?Serial(late8):-1)}");
   app.Chart=null;Put("steamChart",null);session.Next();Call("ClosePlay");Call("RefreshState");
   link.EnsurePlay(steamB.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();Call("DropPassedPlay");
   if(Play()!=null)Fail("같은 패턴의 다음 판 자리가 고정됐는데 끝난 판이 남음");
   Press(Result);
   if(Request()!=null||session.Pending!=null||status.Text!=MainForm.NoResultPlay)Fail("끝난 판이 빠진 뒤 리절트 키가 듦");
   // 모듈이 그 곡의 판을 열기 전에 확정된 판(번호 0): 열린 동안에는 같은 곡의 고정을 제 판으로 보고, 끝난 뒤 같은 패턴의 새 판이 고정되면 뺀다
   link.EndPlay("리절트 흐름 시험: 곡 정보 없음");app.Chart=steamB;session.Next();session.Detect(chartB);Put("steamChart",steamB);Call("NotePlay",chartB,steamB);Call("RefreshState");
   var early=Play();
   if(early==null||Serial(early)!=0)Fail("모듈이 판을 열기 전에 확정된 판의 번호가 0 이 아님");
   link.EnsurePlay(steamB.Key,GearPosition.Left,"리절트 흐름 시험: 같은 판");Locate();Call("DropPassedPlay");
   if(!ReferenceEquals(Play(),early))Fail("번호가 0 인 열린 판이 제 판의 자리 고정으로 빠짐");
   app.Chart=null;Put("steamChart",null);session.Next();Call("ClosePlay");Call("RefreshState");
   link.EndPlay("리절트 흐름 시험: 곡 정보 없음");link.EnsurePlay(steamB.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();Call("DropPassedPlay");
   if(Play()!=null)Fail("번호가 0 인 끝난 판이 같은 패턴의 다음 판 자리가 고정된 뒤에도 남음");
   Pass("곡 정보가 사라진 뒤에도 직전에 확정된 판이 대상임. 다음 판의 SCORE 자리를 찾기 시작한 것만으로는 남음. "
    +"리절트 값이 정해지기 전에 자리가 고정되면 셋째 장이 와도 확인을 열지 않고 요청이 끝나며 그 뒤의 키는 '등록할 패턴이 없습니다'. 확인이 먼저 열렸으면 고정이 와도 그대로이고 저장은 직전 판의 패턴에 쓰임. "
    +"같은 패턴을 이어서 할 때 곡 정보가 빈 뒤에 늦게 온 판독이 판 번호를 지우지 않고, 끝난 판(번호 0 포함)은 같은 패턴의 다음 판 자리가 고정되면 빠짐");

   current="8. 곡 감지가 쉬는 동안의 판 전환";
   // 곡 감지 흐름(Tick)이 쉬는 동안(점수 확인·저장 확인)이나 화면을 읽는 사이에 곡이 끝나고 같은 곡 키의 다음 판이 시작된다.
   // 여기서는 판정 확정부터 실제 Tick 으로 돌린다. 게임 화면에서 읽은 판정은 검사가 넣는다(판정 표시가 보이는 화면, 보이지 않는 빈 화면).
   // 캡처 흐름(CaptureTick)은 돌지 않는다: 그것이 곡 정보가 빈 것을 보고 하는 일은 모듈의 판을 끝내는 것(link.EndPlay)과 SeeSteam 이라 검사가 같은 것을 부른다
   var judgeGate=Field<JudgeGate>("judgeGate");
   Task<ScreenReading> Shown(string? judge)=>Task.FromResult(new ScreenReading(judge,null,"시험 화면",judge==null?RateSource.Unknown:RateSource.Hud));
   // 실제 Tick 으로 곡과 판정을 확정한다: 곡 정보가 잡히고 판정 표시가 1초 넘게 이어진다
   async Task Confirm(SteamChart steam,string judge)
   {
    app.Chart=steam;app.Screen=()=>Shown(judge);await TickOnce();
    await Task.Delay(1100);HoldDetection();await TickOnce();
    if(session.Locked is not {} locked||locked.Judge!=judge||locked.Pattern!=steam.Pattern)Fail($"실제 곡 감지로 판정이 확정되지 않음: {session.Locked} (기다린 판정 {judge})");
   }
   async Task Gap(){app.Chart=null;app.Screen=()=>Shown(null);await TickOnce();link.EndPlay("리절트 흐름 시험: 곡 정보 없음");}   // 곡 사이(곡 정보가 빔)
   var steamC=new SteamChart("FREESTYLE","Fundamental",8,"HARD");var steamD=new SteamChart("FREESTYLE","Fundamental",8,"NORMAL");
   // 저장 확인을 열어 둔 채 같은 곡 키의 다음 판. 판 번호가 0 인 판(모듈이 판을 열기 전에 확정됨)·번호가 있는 판·모듈의 판 번호가 0 일 때(SCORE 자동 인식을 쓸 수 없을 때)
   foreach(var (steamHeld,numbered,located,save) in new[]{(steamC,false,true,true),(steamC,true,true,false),(steamD,false,false,true)})
   {
    var normal=new Selection(song,8,steamHeld.Pattern,"노말",0);var hard=new Selection(song,8,steamHeld.Pattern,"하드",0);
    string which=!located?"모듈의 판 번호가 0 일 때":numbered?"번호가 있는 판의 확인을 취소":"번호가 0 인 판의 확인을 저장";
    await Gap();int counter=link.PlaySerial;
    if(!located)typeof(ScoreLink).GetProperty("PlaySerial")!.SetValue(link,0);
    if(numbered)link.EnsurePlay(steamHeld.Key,GearPosition.Left,"리절트 흐름 시험");
    await Confirm(steamHeld,"노말");var heldPlay=Play();
    if(heldPlay==null||Serial(heldPlay)!=(numbered?link.PlaySerial:0))Fail($"{which}: 판이 확정되지 않았거나 번호가 다름");
    Press(Result);var asked=Request();
    if(asked==null)Fail($"{which}: 리절트 요청이 열리지 않음");
    Rise(asked!,Final,true);var openedHeld=session.Pending;
    app.Chart=null;link.EndPlay("리절트 흐름 시험: 곡 정보 없음");await TickOnce();   // 곡 정보가 빈다(저장 확인은 떠 있다)
    if(!ReferenceEquals(Play(),heldPlay)||Flag(heldPlay!,"Open")||!ReferenceEquals(session.Pending,openedHeld))Fail($"{which}: 저장 확인을 기다리는 동안 곡 정보가 비었는데 판이 끝나지 않았거나 확인이 바뀜");
    app.Chart=steamHeld;await TickOnce();   // 같은 곡 키의 다음 판이 시작됐다(저장 확인은 아직 떠 있다)
    if(located){link.EnsurePlay(steamHeld.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();Notify();}
    if(!ReferenceEquals(Play(),located?null:heldPlay)||!ReferenceEquals(session.Pending,openedHeld))Fail($"{which}: 다음 판 자리가 고정됐다는 알림에 끝난 판이 빠지지 않았거나 확인이 바뀜");
    if(save){
     Press(Yes);await Until(()=>session.Pending==null,"저장 확인이 끝남");
     if(store.Get(normal) is not {Value:Final,PlayCount:1}||store.Get(hard)!=null||!Flag(heldPlay!,"Saved"))Fail($"{which}: 열어 둔 확인이 그 판으로 저장되지 않음: {store.Get(normal)} / {store.Get(hard)}");
    }else{
     Press(No);await Until(()=>session.Pending==null,"저장 확인이 취소됨");
     if(store.Get(hard)!=null||Flag(heldPlay!,"Saved"))Fail($"{which}: 취소한 확인이 저장됨");
    }
    // 곡 감지가 다음 판을 처음부터 보기 전의 플레이 등록 키: 고정된 판정은 끝난 판의 것이다(취소하면 판정이 고정된 채 남는다)
    Press(Register);
    if(Analysis()!=null||session.Pending!=null)Fail($"{which}: 곡 감지가 다음 판을 처음부터 보기 전에 플레이 등록 키가 끝난 판의 판정으로 요청을 엶");
    app.Screen=()=>Shown(null);await TickOnce();   // 곡 감지가 다시 돈다. 다음 판의 판정 표시는 아직 보이지 않는다(빈 화면)
    if(session.Locked!=null||judgeGate.Confirmed!=null||Peek("registeredSteamKey")!=null)Fail($"{which}: 곡 감지가 다시 돌 때 끝난 판의 판정이나 저장한 곡을 다음 판에 씀: {session.Locked} · {judgeGate.Confirmed} · {Peek("registeredSteamKey")}");
    await Confirm(steamHeld,"하드");   // 다음 판의 판정(하드)이 1초 넘게 보인다
    if(Play() is not {} next||ReferenceEquals(next,heldPlay)||Serial(next)!=(located?link.PlaySerial:0)||Flag(next,"Saved")||Flag(next,"ResultTaken"))Fail($"{which}: 다음 판이 끝난 판의 저장 표시를 물려받음");
    Press(Result);
    if(Request()==null||status.Text!=MainForm.ResultChecking)Fail($"{which}: 저장한 적 없는 다음 판에 리절트 키가 듣지 않음");
    Press(No);
    if(Request()!=null)Fail($"{which}: 리절트 요청이 취소되지 않음");
    if(!located){typeof(ScoreLink).GetProperty("PlaySerial")!.SetValue(link,counter);continue;}
    Press(Register);
    if(Analysis()==null||status.Text!=Checking)Fail($"{which}: 저장한 적 없는 다음 판에 플레이 등록 키가 듣지 않음");
    Press(No);
    if(Analysis()!=null||session.Pending!=null)Fail($"{which}: 분석이 취소되지 않음");
   }
   Pass("저장 확인을 열어 둔 채 곡 정보가 비었다가 같은 곡 키의 다음 판이 시작돼도 확인은 그 판(노말)으로 저장·취소되고, 곡 감지가 다시 돌기 전에는 플레이 등록 키가 들지 않으며, "
    +"다시 돌 때 다음 판은 판정을 처음부터 확인(빈 화면에서 고정되지 않음, 하드로 확정)하고 저장 표시를 물려받지 않음. "
    +"번호가 0 인 판·번호가 있는 판은 다음 판 자리 고정 알림에 빠지고 리절트 키와 플레이 등록 키가, 모듈의 판 번호가 0 일 때는 리절트 키가 다음 판에 듦");

   current="8. 점수 확인 중의 판 전환";
   // 리절트 키로 점수를 확인하는 동안(곡 감지가 쉰다) 곡 정보가 비고 같은 곡 키의 다음 판 자리가 고정된다. 판 번호는 0(모듈이 판을 열기 전에 확정됨)
   await Gap();await Confirm(steamC,"노말");var checkingPlay=Play();
   if(checkingPlay==null||Serial(checkingPlay)!=0)Fail("번호가 0 인 판이 확정되지 않음");
   Press(Result);var during=Request();
   if(during==null)Fail("리절트 요청이 열리지 않음");
   app.Chart=null;link.EndPlay("리절트 흐름 시험: 곡 정보 없음");await TickOnce();
   if(Flag(checkingPlay!,"Open")||!ReferenceEquals(Request(),during))Fail("점수를 확인하는 동안 곡 정보가 비었는데 판이 끝나지 않았거나 요청이 바뀜");
   app.Chart=steamC;await TickOnce();link.EnsurePlay(steamC.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();
   Press(Register);   // 리절트 요청 중의 플레이 등록 키(전환)
   if(Analysis()!=null||!ReferenceEquals(Request(),during))Fail("점수를 확인하는 동안 곡이 끝났는데 플레이 등록 키가 끝난 판의 판정으로 요청을 열었거나 리절트 요청이 사라짐");
   Notify();   // 다음 판 자리가 고정됐다는 알림
   if(Play()!=null)Fail("점수를 확인하는 동안 곡이 끝난 뒤 다음 판 자리 고정 알림에 끝난 판이 빠지지 않음");
   Call("PollResult");
   if(!Flag(during!,"Failed")||session.Pending!=null)Fail("끝난 판이 빠졌는데 리절트 요청이 끝나지 않음");
   Press(No);await Settle();Press(Result);
   if(Request()!=null||session.Pending!=null||status.Text!=MainForm.NoResultPlay)Fail("끝난 판이 빠진 뒤 리절트 키가 듦");
   Pass("리절트 키로 점수를 확인하는 동안 곡 정보가 비면 판이 끝나고, 그 뒤 플레이 등록 키로 바꾸지 않으며(리절트 요청은 그대로), 같은 곡 키의 다음 판 자리 고정 알림에 끝난 판(번호 0)이 빠져 요청이 끝남");

   current="8. 저장 확인 중 다른 곡을 거쳐 같은 곡 키로";
   await Gap();await Confirm(steamC,"노말");var crossed=Play();
   Press(Result);var crossing=Request();
   if(crossed==null||crossing==null)Fail("판이 확정되지 않았거나 리절트 요청이 열리지 않음");
   Rise(crossing!,Final,true);var crossedPending=session.Pending;
   app.Chart=steamD;await TickOnce();   // 곡 정보가 비지 않고 다른 패턴으로 바뀐다(저장 확인은 떠 있다)
   if(Flag(crossed!,"Open")||!ReferenceEquals(session.Pending,crossedPending))Fail("저장 확인을 기다리는 동안 다른 곡 정보가 보였는데 판이 끝나지 않았거나 확인이 바뀜");
   app.Chart=steamC;await TickOnce();link.EndPlay("리절트 흐름 시험: 다른 곡");link.EnsurePlay(steamC.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();Notify();
   if(Play()!=null)Fail("다른 곡을 거쳐 돌아온 같은 곡 키의 판 자리가 고정됐는데 끝난 판이 남음");
   Press(No);await Until(()=>session.Pending==null,"저장 확인이 취소됨");
   Press(Result);
   if(Request()!=null||status.Text!=MainForm.NoResultPlay)Fail("확인을 취소한 뒤 리절트 키가 끝난 판을 다시 받음");
   Pass("저장 확인을 기다리는 동안 곡 정보가 비지 않고 다른 곡으로 바뀌어도 판이 끝나고, 같은 곡 키로 돌아온 판의 자리가 고정되면 끝난 판이 빠짐");

   current="8. 화면을 읽는 사이 저장 확인과 판 전환";
   await Gap();link.EnsurePlay(steamC.Key,GearPosition.Left,"리절트 흐름 시험");await Confirm(steamC,"노말");var readPlay=Play();
   if(readPlay==null||Serial(readPlay)==0)Fail("번호가 있는 판이 확정되지 않음");
   var slow=new TaskCompletionSource<ScreenReading>();app.Screen=()=>slow.Task;
   Put("busy",false);var inFlight=(Task)Call("Tick")!;   // 곡 감지가 화면을 읽기 시작했다(아직 끝나지 않았다)
   if(inFlight.IsCompleted)Fail("전제가 어긋남: 곡 감지가 화면을 읽는 중이어야 한다");
   Press(Result);var asked8=Request();
   if(asked8==null)Fail("화면을 읽는 중에 리절트 요청이 열리지 않음");
   Rise(asked8!,Final,true);var readPending=session.Pending;   // 그 사이 저장 확인이 열린다
   app.Chart=null;Call("SeeSteam",new SteamSnapshot(true,null,"시험: 캡처 쪽이 본 곡 정보"));link.EndPlay("리절트 흐름 시험: 곡 정보 없음");   // 캡처 쪽이 곡 정보가 빈 것을 본다
   app.Chart=steamC;link.EnsurePlay(steamC.Key,GearPosition.Left,"리절트 흐름 시험: 같은 패턴의 다음 판");Locate();Notify();   // 같은 곡 키의 다음 판 자리가 고정됐다
   if(Play()!=null)Fail("다음 판 자리 고정 알림에 끝난 판이 빠지지 않음");
   slow.SetResult(new ScreenReading("노말",null,"늦게 끝난 화면",RateSource.Hud));await inFlight;HoldDetection();
   if(Play()!=null||!ReferenceEquals(session.Pending,readPending))Fail($"늦게 끝난 화면 읽기가 끝난 판을 다음 판의 번호로 되살렸거나 확인이 바뀜: {(Play() is {} back?Serial(back):-1)}");
   Press(Yes);await Until(()=>session.Pending==null,"저장 확인이 끝남");
   if(!Flag(readPlay!,"Saved")||store.Get(new Selection(song,8,steamC.Pattern,"노말",0)) is not {Value:Final,PlayCount:2})Fail($"먼저 열린 확인이 그 판으로 저장되지 않음: {store.Get(new Selection(song,8,steamC.Pattern,"노말",0))}");
   app.Screen=()=>Shown(null);await TickOnce();
   if(session.Locked!=null||Play()!=null)Fail("곡 감지가 다시 돌 때 끝난 판의 판정을 다음 판에 씀");
   Press(Result);
   if(Request()!=null||status.Text!=MainForm.NoResultPlay)Fail("끝난 판이 빠진 뒤 리절트 키가 듦");
   Pass("곡 감지가 화면을 읽는 사이 저장 확인이 열리고 곡이 끝나 다음 판 자리가 고정되면, 늦게 끝난 읽기는 판을 적지 않고(끝난 판을 다음 판의 번호로 되살리지 않음) 확인은 그 판으로 저장됨");

   current="8. 곡 정보가 빈 뒤 리절트 키로 직전 판을 저장";
   // 모듈의 판 번호가 늘 0 일 때(SCORE 자동 인식을 쓸 수 없을 때): 곡 감지가 먼저 곡의 끝을 처리한 뒤 리절트 키로 직전 판의 확인을 열고,
   // 같은 곡 키의 다음 판이 시작된 뒤에 저장한다. 다음 판이 '다음 곡을 기다림'에 막히지 않아야 한다
   {
    var normalD=new Selection(song,8,steamD.Pattern,"노말",0);var hardD=new Selection(song,8,steamD.Pattern,"하드",0);
    int savedBefore=store.Get(normalD)?.PlayCount??0;
    await Gap();int counter=link.PlaySerial;typeof(ScoreLink).GetProperty("PlaySerial")!.SetValue(link,0);
    await Confirm(steamD,"노말");var passed=Play();
    if(passed==null||Serial(passed)!=0)Fail("모듈의 판 번호가 0 인 판이 확정되지 않음");
    app.Chart=null;app.Screen=()=>Shown(null);await TickOnce();   // 곡 감지가 먼저 곡의 끝을 처리한다(판정과 곡을 처음부터 본다)
    if(session.Locked!=null||!ReferenceEquals(Play(),passed)||Flag(passed!,"Open"))Fail("곡 정보가 빈 뒤 직전 판이 닫힌 채 남지 않음");
    Press(Result);var askedPassed=Request();
    if(askedPassed==null)Fail("곡 정보가 빈 뒤 직전 판에 리절트 키가 듣지 않음");
    Rise(askedPassed!,Final,true);
    if(session.Pending==null)Fail("직전 판의 저장 확인이 열리지 않음");
    app.Chart=steamD;await TickOnce();   // 같은 곡 키의 다음 판이 시작됐다(저장 확인은 아직 떠 있다)
    Press(Yes);await Until(()=>session.Pending==null,"저장 확인이 끝남");
    if(store.Get(normalD) is not {Value:Final} savedD||savedD.PlayCount!=savedBefore+1||store.Get(hardD)!=null||!Flag(passed!,"Saved"))Fail($"직전 판의 확인이 그 판으로 저장되지 않음: {store.Get(normalD)} / {store.Get(hardD)}");
    if(Peek("registeredSteamKey")!=null)Fail("끝난 판을 저장하며 곡 감지의 '다음 곡을 기다림'을 걺");
    Press(Result);
    if(Request()!=null||session.Pending!=null||status.Text!=MainForm.ResultSaved)Fail("저장한 직전 판에 리절트 키가 다시 듦");
    await Confirm(steamD,"하드");   // 다음 판의 판정(하드)이 1초 넘게 보인다: '다음 곡을 기다리고 있습니다'에 막히지 않는다
    if(Play() is not {} nextD||ReferenceEquals(nextD,passed)||Flag(nextD,"Saved")||Flag(nextD,"ResultTaken"))Fail("다음 판이 직전 판의 저장 표시를 물려받음");
    Press(Result);
    if(Request()==null||status.Text!=MainForm.ResultChecking)Fail("다음 판에 리절트 키가 듣지 않음");
    Press(No);
    if(Request()!=null||store.Get(hardD)!=null)Fail("리절트 요청이 취소되지 않았거나 다음 판의 기록이 생김");
    typeof(ScoreLink).GetProperty("PlaySerial")!.SetValue(link,counter);
   }
   Pass("모듈의 판 번호가 0 일 때 곡 감지가 먼저 곡의 끝을 처리한 뒤 리절트 키로 직전 판의 확인을 열고, 같은 곡 키의 다음 판이 시작된 뒤 저장해도 "
    +"저장 표시는 그 판에만 남고(리절트 키가 다시 듣지 않음) 다음 판은 '다음 곡을 기다림'에 막히지 않고 하드로 확정되어 리절트 키가 듦");

   current="8. 끝난 판을 저장해도 다음 동명곡의 소리 확인을 이어 감";
   // 곡 감지가 먼저 곡의 끝을 처리하고 다음 곡(동명곡)의 소리를 모으기 시작한 뒤, 리절트 키로 직전 판의 확인을 열어 저장한다.
   // 다음 곡의 소리 수집을 끝내지 않아야 한다: 곡 감지는 그 곡을 이미 보고 있어 수집을 다시 만들지 않는다
   {
    var alones=catalog.Songs.Where(s=>s.Name=="Alone").ToList();
    var shared=alones.Count==2?alones[0].Charts.FirstOrDefault(c=>alones[1].Charts.Contains(c)):null;
    if(shared==null)Fail("전제가 어긋남: 곡 목록에 패턴이 같은 동명곡 Alone 둘이 없음");
    var steamTwin=new SteamChart("FREESTYLE","Alone",shared!.Button,shared.Pattern);
    var normalC=new Selection(song,8,steamC.Pattern,"노말",0);int savedBefore=store.Get(normalC)?.PlayCount??0;
    await Gap();await Confirm(steamC,"노말");var endedPlay=Play();
    if(endedPlay==null)Fail("판이 확정되지 않음");
    app.Chart=null;app.Screen=()=>Shown(null);await TickOnce();   // 곡 감지가 먼저 곡의 끝을 처리한다
    app.Chart=steamTwin;await TickOnce();   // 다음 곡은 동명곡: 소리를 모으기 시작한다
    var collecting=Peek("audio");
    if(collecting==null||Peek("resolvedSong")!=null)Fail("전제가 어긋남: 다음 곡(동명곡)의 소리 수집이 시작되지 않음");
    Press(Result);var askedEnded=Request();
    if(askedEnded==null)Fail("다음 곡의 소리를 모으는 동안 직전 판에 리절트 키가 듣지 않음");
    Rise(askedEnded!,Final,true);
    if(session.Pending==null)Fail("직전 판의 저장 확인이 열리지 않음");
    Press(Yes);await Until(()=>session.Pending==null,"저장 확인이 끝남");
    if(store.Get(normalC) is not {Value:Final} savedC||savedC.PlayCount!=savedBefore+1||!Flag(endedPlay!,"Saved"))Fail($"직전 판의 확인이 그 판으로 저장되지 않음: {store.Get(normalC)}");
    bool Alive(object? audio)=>audio!=null&&(int)(typeof(LoopbackAudio).GetField("disposed",Flags)!.GetValue(audio)!)==0;
    if(!ReferenceEquals(Peek("audio"),collecting)||!Alive(collecting))Fail("끝난 판을 저장하며 다음 곡(동명곡)의 소리 수집을 끝냄");
    await TickOnce();
    if(!ReferenceEquals(Peek("audio"),collecting)||!Alive(collecting)||Peek("registeredSteamKey")!=null)Fail("저장 뒤 곡 감지가 다음 곡의 소리 확인을 이어 가지 않음");
    await Gap();   // 곡 정보가 비면 소리 수집을 지운다
    if(Peek("audio")!=null||Alive(collecting))Fail("곡 정보가 빈 뒤 소리 수집이 남음");
   }
   Pass("곡 감지가 먼저 곡의 끝을 처리하고 다음 곡(동명곡 Alone)의 소리를 모으는 동안 리절트 키로 직전 판을 저장해도 "
    +"직전 판은 그 판으로 저장되고 다음 곡의 소리 수집은 그대로 이어지며(곡 감지가 다시 돌아도 같은 수집), 곡 정보가 비면 지워짐");

   current="9. 새로 감지하기";Lock(steamA,chartA);
   if(Play()==null)Fail("판이 확정되지 않음");
   Press(Restart);HoldDetection();
   if(Play()!=null||!session.Running)Fail("새로 감지하기 뒤에 판이 남았거나 감지가 멈춤");
   Press(Result);
   if(Request()!=null||status.Text!=MainForm.NoResultPlay)Fail("새로 감지하기 뒤에 리절트 키가 듦");
   Pass("새로 감지하기는 확정된 판을 잊음");

   current="10. 리절트 키의 지정";
   bindings.SetResult(KeysForTest[0] with{Name=Hotkeys.ResultName});
   if(bindings.Result!=null||bindings.ResultOff?.Contains(KeysForTest[0].Name)!=true||Registered()!=5)Fail($"다섯 동작과 같은 조합인데 지정됐거나 까닭이 없음({bindings.ResultOff})");
   bindings.SetResult(ResultKeyForTest);
   if(bindings.Result==null)throw new CheckUnavailableException($"시험용 리절트 등록 키({Hotkeys.Format(ResultKeyForTest)})를 Windows 에 등록하지 못했다: {bindings.ResultOff}");
   var taken=KeysForTest.ToList();taken[4]=taken[4] with{Key=Keys.F6};bindings.Set(taken);
   if(bindings.Result!=null||bindings.ResultOff==null||Registered()!=5||Hotkeys.Format(bindings.Items[4])!=Hotkeys.Format(ResultKeyForTest))Fail("다섯 동작이 그 조합을 가져갔는데 리절트 키가 남았거나 다섯이 바뀌지 않음");
   bindings.Set(KeysForTest);
   if(bindings.Result==null||bindings.ResultOff!=null||Registered()!=5)Fail("겹침이 풀렸는데 리절트 키가 돌아오지 않음");
   bindings.SetResult(null);
   if(bindings.Result!=null||bindings.ResultOff!=null)Fail("지정을 풀었는데 키나 까닭이 남음");
   // 단축키 설정의 '적용'. 고른 조합은 설정 파일에 적히고, '지정 안 함'을 고르면 키가 없는 값으로 적히고, 그 줄을 건드리지 않으면 적지 않는다
   if(Call("ApplyAllHotkeys",KeysForTest,ResultKeyForTest,null,null,null) is Exception refused)Fail("적용이 거절됨: "+refused.Message);
   if(bindings.Result==null||UserOptions.Load(preferences).ResultKey is not {Key:Keys.F6,Modifiers:7}||!File.Exists(keysFile))Fail("고른 리절트 키가 지정되지 않았거나 설정 파일에 적히지 않음");
   if(Call("ApplyAllHotkeys",KeysForTest,null,ResultKeyForTest,null,null) is Exception refusedOff)Fail("적용이 거절됨: "+refusedOff.Message);
   if(bindings.Result!=null||bindings.ResultOff!=null||UserOptions.Load(preferences).ResultKey is not {Key:Keys.None})Fail("'지정 안 함'을 골랐는데 키가 남았거나 설정 파일에 적히지 않음");
   string kept=File.ReadAllText(preferences);
   if(Call("ApplyAllHotkeys",KeysForTest,null,null,null,null) is Exception refusedSame)Fail("적용이 거절됨: "+refusedSame.Message);
   if(File.ReadAllText(preferences)!=kept||bindings.Result!=null)Fail("리절트 등록의 줄을 건드리지 않았는데 설정이 바뀜");
   Pass("리절트 키가 다섯 동작과 겹치면 그 키만 지정하지 않고 까닭을 남김(다섯은 그대로), 겹침이 풀리면 돌아옴. 단축키 설정의 적용이 고른 조합과 '지정 안 함'을 설정 파일에 적음");

   current="마무리";
   if(Stamp(beside)!=besideAt||Stamp(besideKeys)!=besideKeysAt)Fail("‘UserData’의 records.json 이나 hotkeys.json 을 건드림");
   Pass("‘UserData’의 기록 파일과 단축키 파일은 건드리지 않음");
  }

  using var start=new System.Windows.Forms.Timer(){Interval=200};using var expiry=new System.Windows.Forms.Timer(){Interval=60000};
  start.Tick+=async(_,_)=>{start.Stop();try{await Flow();done=true;}catch(Exception e){error=(e as TargetInvocationException)?.InnerException??e;}finally{expiry.Stop();app.Close();}};
  expiry.Tick+=(_,_)=>{expiry.Stop();error??=new StepFailed(current,"60초 안에 끝나지 않음(시간 초과)");app.Close();};
  start.Start();expiry.Start();Application.Run(app);
  if(!done&&error==null)error=new StepFailed(current,"끝까지 가지 못하고 창이 닫힘");
  Save(error==null,error==null?null:(error as StepFailed)?.Step??current,error?.Message);
  if(error!=null)throw error;
 }
}

using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace LadderRecords;
// 밴 점수표(v1.3.0)의 키가 점수표를 열고 닫기까지의 흐름을 본다(--ban-flow-check. 15초쯤 걸리고 60초가 지나면 시간 초과).
// 단축키는 Windows 가 창에 보내는 메시지(WM_HOTKEY)를 검사가 직접 보낸다. 밴 화면을 읽은 결과(BanSight)는 검사가 만들어 넣는다:
// 화면에서 곡·버튼·패턴을 읽는 것은 단위 시험(BanTests)과 영상 시험(tools\ban_test.py)이 보고, 여기서는 읽은 뒤의 흐름을 본다.
// 시각은 실제 시계다(누른 뒤 3초·2초 같은 기한을 그대로 기다린다).
//
// 보는 것:
//   1. 켜고 끄는 설정이 없다(주 화면에 '하드·맥스 사용'·'OBS 주소 복사'가 없다). 지정한 키는 Windows 에 등록된다
//   2. 감지를 시작하지 않았으면 '감지를 시작한 뒤에' 안내
//   3. 곡까지 정해진 칸이 셋이면 열린다: 창과 OBS 용 상태(/ban-state)에 하드·맥스 최고 SCORE, 기록이 없으면 비운 값. 나머지 칸은 비워 둔다
//   4. 누른 뒤 3초가 지나도 못 정한 칸은 '인식 실패', 그 뒤에 정해지면 값으로 바뀐다. 정해진 칸은 다른 값이 이어 읽혀도 바뀌지 않는다(잠금).
//      점수표를 다시 그리면 그 사이 위로 올라온 다른 최상위 창보다 위로 올라온다(독점 전체화면 대응)
//   5. 같은 키를 다시 누르면 닫힌다
//   6. 후보의 띠가 0.5초 동안 셋보다 적게 보이면 닫힌다
//   7. 점수표를 연 때의 Steam 곡 정보로는 닫히지 않는다(누른 뒤 열리기 전에 바뀐 곡도). 연 뒤 다른 곡이 뜨거나, 곡 정보가 비었다가 다시 뜨면(같은 곡이어도) 닫힌다.
//      곡 정보 없이 열렸으면 곡이 뜰 때 닫힌다
//   8. 2초 안에 열지 못하면 요청이 끝나고 '밴 화면을 찾지 못했습니다'. 화면이 하나도 오지 않아도 같다. 캡처한 화면 한 장을 읽는 길(OfferBan)이 돈다
//   9. 저장 확인이 떠 있어도 열리고 닫힌다(기록을 바꾸지 않는다). 연 채로 저장해도 닫히지 않고 저장한 기록이 칸에 보인다
//  10. 감지를 멈추거나 프로필을 바꾸면 닫힌다
//  11. 키의 지정: 다섯 동작이나 리절트 등록 키와 같으면 지정하지 않고 까닭을 남긴다. 겹침이 풀리면 돌아온다. 단축키 설정의 '적용'이 고른 조합과 '지정 안 함'을 설정 파일에 적는다
// 보지 않는 것: 화면에서 읽는 것, 실제 키 입력, 실제 게임 창 위의 표시(점수표 창은 화면 밖 자리에 띄운다. 그림은 --frame-check 가 본다).
//
// 자료: 필요 없다. 기록과 설정은 실행 파일 옆의 test-data 아래 임시 폴더에 쓴다(‘UserData’는 건드리지 않는다).
// 결과: ban-flow-validation.json (passed, steps, 실패하면 failed_step 과 error)
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041")]
static class BanFlowChecks
{
 [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
 [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,int relation);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,int flags);
 /// <summary>upper 가 lower 보다 위(Z 순서)에 있는가</summary>
 static bool Above(IntPtr upper,IntPtr lower){for(var h=GetWindow(lower,3);h!=IntPtr.Zero;h=GetWindow(h,3))if(h==upper)return true;return false;}   // GW_HWNDPREV
 const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
 const int Port=18774,Yes=104,Start=106,Ban=108;   // 단축키의 등록 번호(주 화면의 Action 번호 + 100)
 // 시험용 키: 기본 키와 겹치지 않게 다섯 동작은 Ctrl+Alt+Shift+F1~F5, 밴 점수표는 Ctrl+Alt+Shift+F7(적용 시험에서는 F8), 리절트 등록은 Ctrl+Alt+Shift+F6
 static readonly List<Hotkey> KeysForTest=Enumerable.Range(0,5).Select(i=>new Hotkey(Hotkeys.Defaults()[i].Name,Keys.F1+i,7)).ToList();
 static readonly Hotkey BanKeyForTest=new(Hotkeys.BanName,Keys.F7,7),OtherBanKey=new(Hotkeys.BanName,Keys.F8,7),ResultKeyForTest=new(Hotkeys.ResultName,Keys.F6,7);
 static readonly Rectangle Away=new(-6000,-4000,1920,1080);   // 점수표 창을 띄울 자리: 어느 모니터에도 걸치지 않는다
 class Probe:MainForm
 {
  internal SteamChart? Chart;
  public Probe(Catalog catalog,string preferences):base(catalog,Port,true,preferences,KeysForTest){}
  protected override SteamSnapshot ReadSteamSnapshot()=>new(true,Chart,"시험용 곡 정보");
  protected override bool GameArea(IntPtr window,out Rectangle area){area=Away;return true;}
 }
 // 점수표 위로 올라오는 다른 최상위 창(게임 창이 최상위로 올라온 경우의 대신). 화면 밖 자리에 뜨고 포커스를 받지 않는다
 sealed class Rival:Form
 {
  public Rival(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(Away.Left,Away.Top,200,100);Text="시험용 최상위 창";}
  protected override bool ShowWithoutActivation=>true;
  protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x8|0x80|0x08000000;return p;}}   // WS_EX_TOPMOST, TOOLWINDOW, NOACTIVATE
 }
 sealed class StepFailed:Exception{public string Step{get;}public StepFailed(string step,string message):base($"{step}: {message}"){Step=step;}}

 public static void Run(Catalog catalog)
 {
  string folder=Path.Combine(AppContext.BaseDirectory,"test-data",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  string resultPath=Path.Combine(AppContext.BaseDirectory,"ban-flow-validation.json");File.Delete(resultPath);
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
  var session=Field<Session>("session");var status=Field<Label>("status");var bindings=Field<Hotkeys>("hotkeys");
  bool Armed()=>(bool)typeof(Hotkeys).GetField("banRegistered",Flags)!.GetValue(bindings)!;
  int Registered()=>((System.Collections.ICollection)typeof(Hotkeys).GetField("registered",Flags)!.GetValue(bindings)!).Count;
  // 후보 다섯: 곡 목록의 앞쪽 곡에서 서로 다른 V-ARCHIVE 번호로 하나씩. 0번 칸은 하드 기록, 1번 칸은 맥스 기록, 나머지는 기록 없음
  var picks=catalog.Songs.Where(s=>s.Charts.Count>0).GroupBy(s=>s.SourceId).Select(g=>g.First()).Take(BanScreen.Slots).ToArray();
  var cards=picks.Select(s=>new BanCard(s.Charts[0].Button,s.Charts[0].Pattern,s.SourceId,"시험")).ToArray();
  string Key(int slot,string judge)=>$"{picks[slot].Id}|{cards[slot].Button}|{cards[slot].Pattern}|{judge}";
  const int HardScore=991234,MaxScore=987117;
  // 기록을 낸 날: 하드는 같은 점수를 두 번 냈고 나중 날을 먼저 넣는다(보이는 날은 넣은 차례가 아니라 마지막으로 낸 날). 맥스는 한 번
  var hardLast=new DateTime(2026,12,2,9,0,0,DateTimeKind.Local);var hardFirst=new DateTime(2026,10,21,10,0,0,DateTimeKind.Local);var maxAt=new DateTime(2026,11,3,8,30,0,DateTimeKind.Local);
  var HardCell=new BanCell(HardScore,null,false,new DateOnly(2026,12,2));var MaxCell=new BanCell(null,MaxScore,false,null,new DateOnly(2026,11,3));
  var steamA=new SteamChart("LADDER",picks[0].Name,cards[0].Button!.Value,cards[0].Pattern!);var steamB=steamA with{Name=picks[1].Name};
  var steps=new List<string>();string current="준비";Exception? error=null;bool done=false;
  using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(3)};

  // 앱이 스스로 화면을 읽으러 가지 않게 한다: 곡 감지가 "읽는 중"이라고 여기게 하고, 두 타이머를 세운다(밴 점수표의 기한은 검사가 PollBan 을 불러 넘긴다)
  void Hold(){Put("busy",true);Field<System.Windows.Forms.Timer>("timer").Stop();Field<System.Windows.Forms.Timer>("captureTimer").Stop();}
  void Fail(string message)=>throw new StepFailed(current,$"{message} (상태 글: {status.Text})");
  void Pass(string what){steps.Add("PASS: "+what);}
  void Press(int id){SendMessage(app.Handle,0x0312,(IntPtr)id,IntPtr.Zero);Hold();}   // 앱이 처리하고 나서 돌아온다
  Button? Named(Control parent,string text){foreach(Control c in parent.Controls){if(c is Button b&&b.Text==text)return b;if(Named(c,text) is Button inner)return inner;}return null;}
  object? Request()=>Peek("activeBan");
  BanSheet? Sheet()=>(BanSheet?)Peek("banSheet");
  bool Open()=>Request() is {} request&&(bool)request.GetType().GetField("Open")!.GetValue(request)!;
  IReadOnlyList<BanCell?> Cells()=>Sheet()?.Cells??Array.Empty<BanCell?>();
  BanSight Sight(params int[] slots)=>new(Enumerable.Range(0,BanScreen.Slots).Select(s=>slots.Contains(s)?cards[s]:new BanCard(null,null,null,"none")).ToArray());
  // 0.1초 간격으로 읽은 화면을 count 장 넣는다(요청이 끝나면 멈춘다). 그 사이에 기한(PollBan)도 넘긴다
  async Task Feed(BanSight sight,int count)
  {
   for(int i=0;i<count;i++)
   {
    await Task.Delay(100);Hold();
    if(Request() is not {} request)return;
    Call("OnBanSight",request,Stopwatch.GetTimestamp(),sight);Call("PollBan");
   }
  }
  async Task<JsonElement> State()
  {
   string text=await http.GetStringAsync($"http://127.0.0.1:{Port}/ban-state");Hold();
   return JsonDocument.Parse(text).RootElement;
  }
  // 열린 점수표: 창과 OBS 용 상태가 같은 칸을 보이는가
  async Task Showing(params BanCell?[] wanted)
  {
   if(!Open()||Sheet()?.ShownAt==null)Fail("점수표가 열려 있지 않음");
   if(Sheet()!.ShownAt!=BanSheetArt.Place(Away))Fail($"점수표 창의 자리가 다름: {Sheet()!.ShownAt}");
   var cells=Cells();
   if(!cells.SequenceEqual(wanted))Fail($"점수표 창의 칸이 다름: [{string.Join(", ",cells.Select(c=>c?.ToString()??"-"))}]");
   var state=await State();
   if(!state.GetProperty("open").GetBoolean())Fail("/ban-state 가 열려 있지 않다고 함");
   static DateOnly? Day(JsonElement c,string name)=>c.GetProperty(name) is {ValueKind:JsonValueKind.String} d?DateOnly.ParseExact(d.GetString()!,"yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture):null;
   var shown=state.GetProperty("cells").EnumerateArray().Select(c=>c.ValueKind==JsonValueKind.Null?(BanCell?)null:
    new BanCell(c.GetProperty("hard").ValueKind==JsonValueKind.Null?null:c.GetProperty("hard").GetInt32(),c.GetProperty("max").ValueKind==JsonValueKind.Null?null:c.GetProperty("max").GetInt32(),c.GetProperty("failed").GetBoolean(),Day(c,"hardDay"),Day(c,"maxDay"))).ToArray();
   if(!shown.SequenceEqual(wanted))Fail($"/ban-state 의 칸이 다름: {state}");
  }
  async Task Closed(string what)
  {
   if(Request()!=null)Fail(what+": 요청이 남음");
   if(Sheet()?.ShownAt!=null)Fail(what+": 점수표 창이 남음");
   if((await State()).GetProperty("open").GetBoolean())Fail(what+": /ban-state 가 열려 있다고 함");
  }
  // 누르고 세 칸을 0.1초 간격으로 세 장 넣어 연다
  async Task OpenSheet()
  {
   Press(Ban);
   if(Request()==null)Fail("키를 눌렀는데 요청이 열리지 않음");
   await Feed(Sight(0,1,2),3);
   if(!Open())Fail("세 칸이 세 장 이어졌는데 열리지 않음");
  }
  void Save(bool passed,string? failedStep=null,string? message=null)=>File.WriteAllText(resultPath,JsonSerializer.Serialize(new{passed,steps,failed_step=failedStep,error=message},
   new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));

  async Task Flow()
  {
   current="준비";
   if(Registered()!=5)throw new CheckUnavailableException($"시험용 전역 단축키(Ctrl+Alt+Shift+F1~F5) 다섯 개를 Windows 에 등록하지 못했다(등록된 것 {Registered()}개). 다른 프로그램이 그 키를 쓰고 있거나 단축키 검사가 이미 돌고 있다.");
   if(!ReferenceEquals(Field<RecordStore>("store"),store))Fail("전제가 어긋남: 주 화면이 임시 기록 파일을 써야 한다");
   if(bindings.Ban!=null||Armed())Fail("전제가 어긋남: 시험용 키로 띄운 주 화면은 밴 점수표 키를 아직 Windows 에 등록하지 않아야 한다");
   if(picks.Length<BanScreen.Slots)Fail("곡 목록에 후보로 쓸 곡이 다섯이 안 됨");
   store.Add(new Selection(picks[0].Id,cards[0].Button!.Value,cards[0].Pattern!,"하드",0),HardScore,hardLast);
   store.Add(new Selection(picks[0].Id,cards[0].Button!.Value,cards[0].Pattern!,"하드",0),HardScore,hardFirst);
   store.Add(new Selection(picks[1].Id,cards[1].Button!.Value,cards[1].Pattern!,"맥스",0),MaxScore,maxAt);
   if(store.Best(Key(0,"하드"))?.Score!=HardScore||store.Best(Key(1,"맥스"))?.Score!=MaxScore)Fail("시험용 기록이 들지 않음");
   Hold();

   current="1. 설정 없음";
   bool Listed(Control parent,string text){foreach(Control c in parent.Controls)if(c.Text==text||Listed(c,text))return true;return false;}
   if(Listed(app,"하드·맥스 사용")||Listed(app,"OBS 주소 복사"))Fail("주 화면에 없앤 '하드·맥스 사용'이나 'OBS 주소 복사'가 남음");
   Put("banKeyChoice",BanKeyForTest);bindings.SetBan(BanKeyForTest);   // 앱이 뜰 때 하는 것과 같다(시험용 키로 띄운 주 화면은 밴 점수표 키를 걸지 않고 뜬다)
   if(bindings.Ban==null&&bindings.BanOff!=null)throw new CheckUnavailableException($"시험용 밴 점수표 키({Hotkeys.Format(BanKeyForTest)})를 Windows 에 등록하지 못했다: {bindings.BanOff}");
   if(bindings.Ban is not {Key:Keys.F7,Modifiers:7}||!Armed())Fail("지정한 키가 Windows 에 등록되지 않음");
   Pass("켜고 끄는 설정이 없음(주 화면에 '하드·맥스 사용'·'OBS 주소 복사'가 없음). 지정한 키는 그대로 Windows 에 등록됨");

   current="2. 감지 전";
   Press(Ban);
   if(Request()!=null||status.Text!=MainForm.BanNeedsDetection)Fail("감지를 시작하지 않았는데 요청이 열렸거나 안내가 다름");
   Press(Start);if(!session.Running)Fail("감지가 시작되지 않음");
   var windowType=typeof(MainForm).GetNestedType("WindowItem",BindingFlags.NonPublic)!;
   var window=Activator.CreateInstance(windowType,app.Handle,"시험용 게임 창")!;var windows=Field<ComboBox>("windows");windows.Items.Add(window);windows.SelectedItem=window;Hold();
   Pass("감지를 시작하지 않았으면 '"+MainForm.BanNeedsDetection+"'");

   current="3. 세 칸이면 열림";
   Press(Ban);
   if(Request()==null)Fail("요청이 열리지 않음");
   await Feed(Sight(0,1,2),2);
   if(Open())Fail("두 장 만에 열림(같은 값이 세 장, 0.18초 이상 이어져야 한다)");
   await Feed(Sight(0,1,2),1);
   if(!Open())Fail("세 칸이 세 장 이어졌는데 열리지 않음");
   await Showing(HardCell,MaxCell,new BanCell(null,null),null,null);
   Pass("곡까지 정해진 칸이 셋이면 열림. 창과 /ban-state 에 하드·맥스 최고 SCORE 와 그 기록을 낸 날(같은 점수를 두 번 냈으면 마지막 날, 넣은 차례와 무관. 기록이 없으면 빈 값), 못 정한 칸은 비움");

   current="4. 인식 실패";
   var rival=new Rival();rival.Show();SetWindowPos(rival.Handle,(IntPtr)(-1),0,0,0,0,0x13);Hold();   // HWND_TOPMOST, SWP_NOSIZE|NOMOVE|NOACTIVATE
   if(!Above(rival.Handle,Sheet()!.Handle))Fail("전제가 어긋남: 뒤에 올린 최상위 창이 점수표 위에 있어야 한다");
   while(Request() is {} pending&&Stopwatch.GetElapsedTime((long)pending.GetType().GetField("PressedAt")!.GetValue(pending)!).TotalSeconds<BanWatch.Part+.05)await Feed(Sight(0,1,2),1);
   await Feed(Sight(0,1,2),1);
   await Showing(HardCell,MaxCell,new BanCell(null,null),new BanCell(null,null,true),new BanCell(null,null,true));
   if(!Above(Sheet()!.Handle,rival.Handle))Fail("점수표를 다시 그렸는데 그 사이 위로 올라온 다른 최상위 창 아래에 남음");
   rival.Dispose();Hold();
   await Feed(Sight(0,1,2,3),3);
   await Showing(HardCell,MaxCell,new BanCell(null,null),new BanCell(null,null),new BanCell(null,null,true));
   await Feed(new BanSight(Sight(0,1,2,3).Cards.Select((card,slot)=>slot==0?cards[4]:card).ToArray()),4);   // 첫 칸에 다른 곡이 네 장 이어 읽힌다
   await Showing(HardCell,MaxCell,new BanCell(null,null),new BanCell(null,null),new BanCell(null,null,true));
   Pass($"누른 뒤 {BanWatch.Part:0.#}초가 지나도 못 정한 칸은 '인식 실패', 그 뒤에 정해지면 값으로 바뀜. 정해진 칸은 다른 값이 이어 읽혀도 그대로(잠금). 다시 그리면 그 사이 위로 올라온 다른 최상위 창보다 위로 올라옴");

   current="5. 같은 키로 닫힘";
   Press(Ban);await Closed("같은 키");
   Pass("같은 키를 다시 누르면 닫힘(창과 /ban-state 모두)");

   current="6. 후보 사라짐";
   await OpenSheet();
   await Feed(Sight(0,1),3);
   if(!Open())Fail("띠가 둘로 줄자마자 닫힘(0.5초 이어져야 한다)");
   await Feed(Sight(0,1),5);
   await Closed("후보 사라짐");
   if(status.Text==MainForm.BanNotFound)Fail("후보가 사라져 닫혔는데 '찾지 못했습니다'를 알림");
   Pass("후보의 띠가 0.5초 동안 셋보다 적게 보이면 닫힘(알림 없음)");

   current="7. Steam 곡 정보";
   app.Chart=steamA;
   await OpenSheet();
   Call("PollBan");Call("PollBan");
   if(!Open())Fail("누르기 전부터 있던 곡 정보로 닫힘");
   app.Chart=steamB;Call("PollBan");
   await Closed("Steam 이 다른 곡을 알림");
   // 누른 뒤 열리기 전에 곡 정보가 바뀌었다: 연 때의 곡이 기준이다
   app.Chart=steamA;Press(Ban);
   if(Request()==null)Fail("요청이 열리지 않음");
   await Feed(Sight(0,1,2),2);
   if(Open())Fail("두 장 만에 열림");
   app.Chart=steamB;await Feed(Sight(0,1,2),1);
   if(!Open())Fail("누른 뒤 열리기 전에 바뀐 곡 정보로 열리자마자 닫혔거나 열리지 않음");
   Call("PollBan");Call("PollBan");
   if(!Open())Fail("연 때 이미 있던 곡 정보로 닫힘");
   // 연 뒤 곡 정보가 비었다가 같은 곡이 다시 뜬다(첫 라운드 곡을 새로 알렸다)
   app.Chart=null;Call("PollBan");
   if(!Open())Fail("곡 정보가 비자마자 닫힘");
   app.Chart=steamB;Call("PollBan");
   await Closed("곡 정보가 비었다가 같은 곡이 다시 뜸");
   // 곡 정보 없이 열렸다
   app.Chart=null;
   await OpenSheet();Call("PollBan");
   if(!Open())Fail("곡 정보가 없는 채로 열렸는데 닫힘");
   app.Chart=steamA;Call("PollBan");
   await Closed("곡 정보 없이 연 뒤 곡이 뜸");
   app.Chart=null;
   Pass("점수표를 연 때의 Steam 곡 정보로는 닫히지 않음(누른 뒤 열리기 전에 바뀐 곡도). 연 뒤 다른 곡이 뜨거나, 곡 정보가 비었다가 다시 뜨면(같은 곡이어도) 닫힘. 곡 정보 없이 열렸으면 곡이 뜰 때 닫힘");

   current="8. 못 엶";
   Press(Ban);
   var request=Request()!;
   using(var blank=new Bitmap(BanScreen.Width,BanScreen.Height,PixelFormat.Format32bppArgb))Call("OfferBan",request,blank,Stopwatch.GetTimestamp());
   var watch=Stopwatch.StartNew();
   while((int)request.GetType().GetField("Frames")!.GetValue(request)! == 0){if(watch.ElapsedMilliseconds>3000)Fail("캡처한 화면 한 장을 읽지 못함(OfferBan)");await Task.Delay(30);Hold();}
   await Feed(Sight(),25);
   if(Request()!=null)Fail("2초가 지났는데 요청이 남음");
   if(status.Text!=MainForm.BanNotFound)Fail("2초 안에 열지 못했는데 '밴 화면을 찾지 못했습니다'가 아님");
   await Closed("못 엶");
   status.Text="시험: 다음 안내를 기다림";Press(Ban);
   watch.Restart();
   while(Request()!=null){if(watch.ElapsedMilliseconds>5000)Fail("화면이 오지 않는데 요청이 끝나지 않음");await Task.Delay(100);Hold();Call("PollBan");}
   if(watch.Elapsed.TotalSeconds<BanWatch.Wait+MainForm.BanIdle-.3||status.Text!=MainForm.BanNotFound)Fail($"화면이 오지 않을 때 {watch.Elapsed.TotalSeconds:0.0}초 만에 끝났거나 안내가 다름");
   Pass("2초 안에 열지 못하면 요청이 끝나고 '밴 화면을 찾지 못했습니다'(화면이 하나도 오지 않으면 3초). 캡처한 화면 한 장을 읽는 길이 돎");

   current="9. 저장 확인 중";
   session.Begin(store.Active.Id,null,null,ScoreValue.Rate(HardScore),HardScore,true,new Selection(picks[2].Id,cards[2].Button!.Value,cards[2].Pattern!,"하드",0),null);
   if(session.Pending==null)Fail("시험용 저장 확인이 열리지 않음");
   await OpenSheet();
   Press(Ban);await Closed("저장 확인 중 같은 키");
   if(session.Pending==null)Fail("밴 점수표 키가 저장 확인을 건드림");
   // 연 채로 저장 확인에서 저장한다: 점수표는 닫히지 않고, 저장한 기록이 칸에 보인다
   await OpenSheet();
   Press(Yes);
   if(session.Pending!=null||store.Best(Key(2,"하드"))?.Score!=HardScore)Fail("저장 확인의 저장이 기록에 쓰이지 않음");
   await Feed(Sight(0,1,2),2);
   if(!Open())Fail("저장 확인에서 저장하자 점수표가 닫힘");
   await Showing(HardCell,MaxCell,new BanCell(HardScore,null,false,DateOnly.FromDateTime(store.Best(Key(2,"하드"))!.At!.Value.ToLocalTime())),null,null);   // 방금 저장한 판의 날
   Press(Ban);await Closed("저장 뒤 같은 키");
   Pass("저장 확인이 떠 있어도 열리고 닫힘(저장 확인은 그대로). 연 채로 저장해도 닫히지 않고, 저장한 기록이 창과 /ban-state 의 칸에 보임");

   current="10. 감지 중지·프로필";
   await OpenSheet();
   Named(app,"중지 / 숨기기")!.PerformClick();Hold();
   if(session.Running)Fail("감지가 멈추지 않음");
   await Closed("감지 중지");
   Press(Start);if(!session.Running)Fail("감지가 다시 시작되지 않음");
   if(!ReferenceEquals(windows.SelectedItem,window))Fail("감지를 다시 시작하자 시험용 게임 창의 선택이 풀림");
   await OpenSheet();
   string first=store.Active.Id;store.Create("밴 시험",false);
   if(store.Active.Id==first)store.Select(store.Data.Profiles.First(p=>p.Id!=first).Id);
   Call("PollBan");await Closed("프로필 변경");
   store.Select(first);
   Pass("감지를 멈추거나 프로필을 바꾸면 닫힘");

   current="11. 키의 지정";
   Put("resultKeyChoice",ResultKeyForTest);   // '적용'이 리절트 등록 키를 다시 걸 때 기본 키(Ctrl+F7)가 아니라 시험용 키를 걸게 한다
   bindings.SetBan(KeysForTest[0]);
   if(bindings.Ban!=null||Armed()||bindings.BanOff?.Contains(KeysForTest[0].Name)!=true||Registered()!=5)Fail($"다섯 동작과 같은 조합인데 지정됐거나 까닭이 없음({bindings.BanOff})");
   bindings.SetBan(BanKeyForTest);
   bindings.SetResult(BanKeyForTest with{Name=Hotkeys.ResultName});
   if(bindings.Result==null)throw new CheckUnavailableException($"시험용 리절트 등록 키를 Windows 에 등록하지 못했다: {bindings.ResultOff}");
   if(bindings.Ban!=null||Armed()||bindings.BanOff?.Contains(Hotkeys.ResultName)!=true)Fail($"리절트 등록 키와 같은 조합인데 지정됐거나 까닭이 없음({bindings.BanOff})");
   bindings.SetResult(ResultKeyForTest);
   if(bindings.Ban is not {Key:Keys.F7}||!Armed()||bindings.BanOff!=null)Fail("겹침이 풀렸는데 밴 점수표 키가 돌아오지 않음");
   bindings.SetResult(null);
   if(bindings.Ban is not {Key:Keys.F7}||!Armed())Fail("리절트 등록 키를 내리자 밴 점수표 키가 사라짐");
   // 단축키 설정의 '적용'. 고른 조합은 설정 파일에 적히고, '지정 안 함'을 고르면 키가 없는 값으로 적히고, 그 줄을 건드리지 않으면 적지 않는다
   if(Call("ApplyAllHotkeys",KeysForTest,null,null,OtherBanKey,bindings.Ban) is Exception refused)Fail("적용이 거절됨: "+refused.Message);
   if(bindings.Ban is not {Key:Keys.F8,Modifiers:7}||!Armed()||UserOptions.Load(preferences).BanKey is not {Key:Keys.F8,Modifiers:7}||!File.Exists(keysFile))Fail("고른 밴 점수표 키가 지정되지 않았거나 설정 파일에 적히지 않음");
   if(Call("ApplyAllHotkeys",KeysForTest,null,null,null,bindings.Ban) is Exception refusedOff)Fail("적용이 거절됨: "+refusedOff.Message);
   if(bindings.Ban!=null||Armed()||bindings.BanOff!=null||UserOptions.Load(preferences).BanKey is not {Key:Keys.None})Fail("'지정 안 함'을 골랐는데 키가 남았거나 설정 파일에 적히지 않음");
   string kept=File.ReadAllText(preferences);
   if(Call("ApplyAllHotkeys",KeysForTest,null,null,null,null) is Exception refusedSame)Fail("적용이 거절됨: "+refusedSame.Message);
   if(File.ReadAllText(preferences)!=kept||bindings.Ban!=null)Fail("밴 점수표의 줄을 건드리지 않았는데 설정이 바뀜");
   if(Call("ApplyAllHotkeys",KeysForTest,null,null,KeysForTest[1] with{Name=Hotkeys.BanName},null) is not HotkeyTaken {Index:6})Fail("다섯 동작과 같은 조합을 골랐는데 밴 점수표 줄의 거절이 아님");
   if(File.ReadAllText(preferences)!=kept||bindings.Ban!=null||Registered()!=5)Fail("거절된 적용이 설정이나 키를 바꿈");
   Pass("밴 점수표 키가 다섯 동작이나 리절트 등록 키와 겹치면 지정하지 않고 까닭을 남김. 겹침이 풀리면 돌아옴. 단축키 설정의 적용이 고른 조합과 '지정 안 함'을 설정 파일에 적고, 겹치는 조합은 그 줄에서 거절함");

   current="마무리";
   if((await http.GetStringAsync($"http://127.0.0.1:{Port}/ban")).Contains("fetch(base+'ban-state'")!=true)Fail("/ban 이 점수표 페이지를 주지 않음");
   // 주 화면의 밴 화면 주소: OBS 주소 아래에 이 PC 의 /ban(송출 PC용은 '밴 화면 복사'. 송출용 서버의 ban·ban-state 는 --overlay-check smoke 가 본다). 클립보드는 건드리지 않는다
   if(Field<InputBox>("banAddressBox").Box.Text!=$"http://127.0.0.1:{Port}/ban")Fail("주 화면의 밴 화면 주소가 다름");
   if(Named(app,"밴 화면 복사")==null)Fail("송출 PC용 주소 줄에 '밴 화면 복사'가 없음");
   Hold();
   if(Stamp(beside)!=besideAt||Stamp(besideKeys)!=besideKeysAt)Fail("‘UserData’의 records.json 이나 hotkeys.json 을 건드림");
   Pass("/ban 이 점수표 페이지를 줌. 주 화면이 OBS 주소 아래에 이 PC 의 /ban 을 보이고 송출 PC용 줄에 '밴 화면 복사'가 있음. ‘UserData’의 기록 파일과 단축키 파일은 건드리지 않음");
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

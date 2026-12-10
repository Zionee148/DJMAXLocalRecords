using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace LadderRecords;
// 게임 창 따라가기(MainForm.GameWindow.cs)를 본다(--game-window-check. 20초쯤 걸리고 60초가 지나면 시간 초과).
// 게임 대신 이 실행 파일을 시험용 창으로 띄운다(--game-window-stand-in <제목> [late]. late 면 '<제목> 작은 창'을 띄우고 '<제목>'은 숨긴 채 만든다. 화면 밖 자리에 뜨고 포커스를 받지 않는다. 1분 뒤 스스로 끝난다. 검사가 띄운 것만 그 번호로 끝낸다).
// 게임 프로세스를 찾는 것(FindGameProcess)은 검사가 바꿔 넣는다: 실제 게임을 이름으로 찾는 것과 독점 전체화면은 실제 게임에서만 본다.
//
// 보는 것:
//   1. 게임이 없으면 앱이 고른 창을 그대로 둔다
//   2. 게임이 켜지면 3초 안에 그 창을 고른다. 진단 기록에 game-window 한 줄. 앱 창이 앞으로 오거나 활성화되지 않는다(앞에 있던 창이 그대로 앞에 있고, 주 화면의 Activated 가 0번)
//      앞 창: 이 검사가 앞을 쥐고 있으면 검사의 다른 창(시험용 앞 창)을 앞에 둔다. 셸에서 띄워 앞을 쥐지 못했으면 그때 앞에 있는 다른 프로그램의 창이 그대로인지 본다
//      (Windows 는 앞을 쥐지 않은 프로세스의 활성화를 막으므로 그때는 '바뀌지 않음'이 약한 확인이다. 주 화면의 Activated 는 어느 때나 본다. 검사 도중 사용자가 창을 바꾸면 실패한다: 다시 돌린다)
//   3. 게임을 껐다 다시 켜면 새 창을 고르고, 목록에 닫힌 창이 남지 않는다
//   4. '목록 갱신'은 게임의 창을 고른다. 사용자가 목록에서 고른 다른 창은 게임을 다시 켜도 그대로 둔다
//   5. 사용자가 고른 그 창이 닫히면 게임의 창을 고른다
//   6. 게임이 작은 창(안쪽 100×100 미만)을 먼저 띄우고 그 창이 열린 채로 플레이 창을 맨 앞에 띄우면 3초 안에 플레이 창으로 바꾼다.
//      시험용 창의 프로세스가 작은 창을 띄우고 플레이 창은 숨긴 채 만들어 두면, 검사가 그 창을 보이게 하고 맨 앞에 둔다.
//      그 전에 플레이 창을 최소화한 채로 맨 앞에 두면 그 창으로 옮기지 않는다
//   7. 고른 게임 창을 최소화하면 같은 게임의 다른 창이 맨 앞에 있고 작지 않아도 바꾸지 않고, 다시 고르지도 않는다(인식을 지우지 않는다. epoch 그대로)
//   8. 따라가기가 목록을 다시 만들어 같은 창을 고르면(확인한 창이 그 사이 사라진 경우) 인식을 지우지 않고 기록도 남기지 않는다.
//      그 사이에 창이 사라지게 할 수는 없어 목록 다시 만들기(ListWindows)를 따라가기와 같은 인자로 직접 부른다. '목록 갱신'은 전처럼 같은 창이어도 인식을 처음부터 한다
//   9. 따라가기가 작은 창에서 옮기려고 맨 앞 창을 확인한 뒤 맨 앞 창이 바뀌어도, 확인한 그 창을 고른다.
//      창 목록 읽기(ReadWindows)를 바꿔 넣어, 따라가기가 플레이 창이 맨 앞인 목록을 읽은 바로 뒤에 작은 창을 맨 앞에 올린다
//  10. 코드로 넣은 창(다른 개발용 검사가 넣는 가짜 게임 창)은 바꾸지 않는다
// 보지 않는 것: 실제 게임, 실제 마우스로 목록을 고르는 것(사용자가 고른 것은 그 처리기 UserPickedWindow 를 직접 부른다), 점수 확인·저장 확인 중에 바꾸지 않는 것.
//
// 자료: 필요 없다. 설정은 실행 파일 옆의 test-data 아래 임시 폴더에 쓴다. 진단 기록은 실행 파일 옆의 diagnostics 에 쓰인다(새 시험 폴더에서 돌린다).
// 결과: game-window-validation.json (passed, steps, 실패하면 failed_step 과 error)
[System.Runtime.Versioning.SupportedOSPlatform("windows10.0.19041")]
static class GameWindowChecks
{
 internal const string StandInFlag="--game-window-stand-in";
 const int Port=18784;
 const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Instance;
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();[DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int cx,int cy,uint flags);[DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);[DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
 delegate bool EnumProc(IntPtr h,IntPtr l);[DllImport("user32.dll")]static extern bool EnumWindows(EnumProc f,IntPtr l);
 sealed class StandIn:Form
 {
  public StandIn(string title,bool small=false){Text=title;FormBorderStyle=small?FormBorderStyle.None:FormBorderStyle.FixedSingle;StartPosition=FormStartPosition.Manual;Bounds=small?new Rectangle(-6000,-4000,64,64):new Rectangle(-6000,-4000,400,300);}   // 작은 창: 안쪽 64×64
  protected override bool ShowWithoutActivation=>true;
  protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80|0x08000000;return p;}}   // TOOLWINDOW(작업 표시줄에 안 보인다. 주인 창은 두지 않는다), NOACTIVATE
 }
 // 시험용 창의 프로세스(검사가 띄운다)
 public static bool Handle(string[] args)
 {
  if(args[0]!=StandInFlag)return false;
  string title=args.Length>1?args[1]:"시험용 게임 창";bool late=args.Length>2&&args[2]=="late";
  using var play=late?new StandIn(title):null;if(play!=null)_=play.Handle;   // 숨긴 채 만든 플레이 창(검사가 보이게 한다)
  using var form=late?new StandIn(title+" 작은 창",true):new StandIn(title);
  using var expiry=new System.Windows.Forms.Timer{Interval=60000};expiry.Tick+=(_,_)=>form.Close();expiry.Start();
  Application.Run(form);return true;
 }
 sealed class StepFailed:Exception{public string Step{get;}public StepFailed(string step,string message):base($"{step}: {message}"){Step=step;}}

 public static void Run(Catalog catalog)
 {
  string folder=Path.Combine(AppContext.BaseDirectory,"test-data",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  string resultPath=Path.Combine(AppContext.BaseDirectory,"game-window-validation.json");File.Delete(resultPath);
  string logFolder=Path.Combine(AppContext.BaseDirectory,"diagnostics");
  var steps=new List<string>();string current="준비";Exception? error=null;bool done=false;
  var started=new List<Process>();
  using var app=CheckPorts.Open(Port,()=>new MainForm(catalog,Port,false,Path.Combine(folder,"preferences.json")));
  using var focus=new Form{Text="시험용 앞 창",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(-6000,-3500,300,200),ShowInTaskbar=false};
  object? Peek(string name)=>typeof(MainForm).GetField(name,Flags)!.GetValue(app);
  void Call(string name)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(app,null);
  var windows=(ComboBox)Peek("windows")!;var status=(Label)Peek("status")!;
  int game=0;app.FindGameProcess=()=>game;
  IntPtr HandleOf(object? item)=>item==null?IntPtr.Zero:(IntPtr)item.GetType().GetProperty("Handle")!.GetValue(item)!;
  IntPtr Selected()=>HandleOf(windows.SelectedItem);
  bool Listed(IntPtr h)=>windows.Items.Cast<object>().Any(i=>HandleOf(i)==h);
  void Fail(string message)=>throw new StepFailed(current,$"{message} (고른 창: '{windows.Text}', 상태 글: {status.Text})");
  void Pass(string what)=>steps.Add("PASS: "+what);
  Process Launch(string title,bool late=false){var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false};start.ArgumentList.Add(StandInFlag);start.ArgumentList.Add(title);if(late)start.ArgumentList.Add("late");var p=Process.Start(start)!;started.Add(p);return p;}
  void End(Process p){try{if(!p.HasExited){p.Kill();p.WaitForExit(3000);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
  async Task<IntPtr> WindowOf(Process p){for(int i=0;i<100;i++){if(MainForm.MainWindows().TryGetValue(p.Id,out var h))return h;await Task.Delay(100);}Fail("시험용 창이 10초 안에 뜨지 않음");return IntPtr.Zero;}
  IntPtr Titled(Process p,string title){var found=IntPtr.Zero;EnumWindows((h,_)=>{GetWindowThreadProcessId(h,out uint process);if(process==p.Id&&MainForm.WindowTitle(h)==title){found=h;return false;}return true;},IntPtr.Zero);return found;}   // 숨은 창도 찾는다
  async Task<bool> Until(Func<bool> ok,int ms){var clock=Stopwatch.StartNew();while(clock.ElapsedMilliseconds<ms){if(ok())return true;await Task.Delay(100);}return ok();}
  // 앞 창(게임이 앞에 있는 것의 대신). 따라가기가 바꾼 뒤에도 그 창이 그대로 앞에 있고 주 화면은 활성화되지 않아야 한다
  IntPtr front=IntPtr.Zero;int activated=0;app.Activated+=(_,_)=>activated++;var fronts=new HashSet<string>();
  bool Ours(IntPtr h){GetWindowThreadProcessId(h,out uint process);return process==Environment.ProcessId;}
  string Describe(IntPtr h){GetWindowThreadProcessId(h,out uint process);string name="?";try{using var p=Process.GetProcessById((int)process);name=p.ProcessName;}catch(ArgumentException){}catch(InvalidOperationException){}return $"{h} '{MainForm.WindowTitle(h)}' ({name})";}
  async Task PutFront()
  {
   if(Ours(GetForegroundWindow())){focus.Activate();await Task.Delay(300);}
   front=GetForegroundWindow();activated=0;
   if(front==app.Handle)Fail("주 화면이 앞에 있어 활성화를 확인할 수 없음");
   fronts.Add(front==focus.Handle?"시험용 앞 창":Ours(front)?"검사의 다른 창":"다른 프로그램의 창");
  }
  void StillFront(){var now=GetForegroundWindow();if(now!=front||activated>0||Form.ActiveForm==app)Fail($"앞 창이 바뀌었거나 주 화면이 활성화됨(앞 창 {Describe(front)} → {Describe(now)}, 주 화면 {app.Handle}, Activated {activated}번. 검사 도중 창을 바꿨으면 다시 돌린다)");}
  int Logged(string title){if(!Directory.Exists(logFolder))return 0;int n=0;foreach(var file in Directory.EnumerateFiles(logFolder,"score-*.log"))using(var reader=new StreamReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))){while(reader.ReadLine() is {} line)if(line.Contains("\"kind\":\"game-window\"")&&line.Contains($"\"title\":\"{title}\""))n++;}return n;}

  async Task Flow()
  {
   current="1. 게임 없음";
   focus.Show();await Task.Delay(300);
   Call("RefreshWindows");   // 바꿔 넣은 게임 찾기로 목록을 다시 만든다(이 PC 에 실제 게임이 켜져 있어도 시험이 그것을 고르지 않게)
   var first=Selected();
   if(windows.SelectedItem==null||!ReferenceEquals(Peek("autoWindow"),windows.SelectedItem))Fail("앱이 스스로 고른 창이 없음");
   await PutFront();await Task.Delay(2500);
   if(Selected()!=first)Fail("게임이 없는데 고른 창이 바뀜");
   StillFront();
   Pass("게임이 없으면 앱이 고른 창(첫 창)을 그대로 둠");

   current="2. 게임이 켜짐";
   var a=Launch("시험용 게임 창 A");var aw=await WindowOf(a);
   await PutFront();int logged=Logged("시험용 게임 창 A");
   game=a.Id;
   if(!await Until(()=>Selected()==aw,3000))Fail("3초 안에 게임의 창을 고르지 않음");
   if(windows.Text!="시험용 게임 창 A"||!ReferenceEquals(Peek("autoWindow"),windows.SelectedItem))Fail("고른 항목의 이름이 다르거나 앱이 고른 것으로 남지 않음");
   StillFront();
   if(Logged("시험용 게임 창 A")!=logged+1)Fail("진단 기록에 game-window 줄이 한 번 남지 않음");
   Pass("게임이 켜지면 3초 안에 그 창을 고름. 진단 기록에 game-window 한 줄. 앞 창은 그대로이고 주 화면이 활성화되지 않음");

   current="3. 게임을 껐다 다시 켬";
   End(a);var b=Launch("시험용 게임 창 B");var bw=await WindowOf(b);
   await PutFront();game=b.Id;
   if(!await Until(()=>Selected()==bw,3000))Fail("3초 안에 새 게임 창을 고르지 않음");
   if(Listed(aw))Fail("닫힌 게임 창이 목록에 남음");
   StillFront();
   Pass("게임을 껐다 다시 켜면 새 창을 고르고 닫힌 창은 목록에서 빠짐. 앞 창은 그대로");

   current="4. 사용자가 고른 다른 창";
   var o=Launch("시험용 다른 창");var ow=await WindowOf(o);
   Call("RefreshWindows");   // 사용자가 '목록 갱신'을 누른 것과 같다
   if(Selected()!=bw||!Listed(ow))Fail("목록 갱신이 게임의 창을 고르지 않았거나 새 창이 목록에 없음");
   windows.SelectedItem=windows.Items.Cast<object>().First(i=>HandleOf(i)==ow);Call("UserPickedWindow");
   End(b);var c=Launch("시험용 게임 창 C");var cw=await WindowOf(c);
   game=c.Id;await Task.Delay(2500);
   if(Selected()!=ow)Fail("사용자가 고른 다른 창을 게임의 창으로 바꿈");
   Pass("'목록 갱신'은 게임의 창을 고름. 사용자가 목록에서 고른 다른 창은 게임을 다시 켜도 그대로 둠");

   current="5. 사용자가 고른 창이 닫힘";
   await PutFront();End(o);
   if(!await Until(()=>Selected()==cw,3000))Fail("사용자가 고른 창이 닫혔는데 3초 안에 게임의 창을 고르지 않음");
   StillFront();
   Pass("사용자가 고른 창이 닫히면 게임의 창을 고름. 앞 창은 그대로");

   current="6. 작은 창을 먼저 띄운 게임";
   End(c);var d=Launch("시험용 게임 창 D",true);var ds=await WindowOf(d);
   if(MainForm.WindowTitle(ds)!="시험용 게임 창 D 작은 창")Fail("시험용 작은 창이 먼저 뜨지 않음(시험 준비)");
   await PutFront();game=d.Id;
   if(!await Until(()=>Selected()==ds,3000))Fail("3초 안에 게임의 작은 창을 고르지 않음");
   var dp=Titled(d,"시험용 게임 창 D");if(dp==IntPtr.Zero)Fail("숨긴 플레이 창을 찾지 못함(시험 준비)");
   int loggedD=Logged("시험용 게임 창 D");
   ShowWindow(dp,7);SetWindowPos(dp,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0010);   // 먼저 최소화한 채로 보이게 해(SW_SHOWMINNOACTIVE) 맨 앞에 둔다. 활성화하지 않는다
   if(!IsIconic(dp)||!MainForm.MainWindows().TryGetValue(d.Id,out var itop)||itop!=dp)Fail("최소화한 플레이 창이 그 프로세스의 맨 앞 창이 되지 않음(시험 준비)");
   var epoch6=Peek("epoch");await Task.Delay(2500);
   if(Selected()!=ds)Fail("같은 게임의 맨 앞 창이 최소화돼 있는데 그 창으로 바꿈");
   if(!Equals(Peek("epoch"),epoch6)||Logged("시험용 게임 창 D")!=loggedD)Fail("최소화한 맨 앞 창 때문에 다시 골라 인식을 지웠거나 기록을 남김");
   ShowWindow(dp,4);   // SW_SHOWNOACTIVATE: 되살린다(활성화하지 않는다)
   SetWindowPos(dp,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0010|0x0040);   // 맨 앞(HWND_TOP)에 보이게. 크기·자리를 두고 활성화하지 않는다
   if(!MainForm.MainWindows().TryGetValue(d.Id,out var dtop)||dtop!=dp)Fail("플레이 창이 그 프로세스의 맨 앞 창이 되지 않음(시험 준비)");
   if(!await Until(()=>Selected()==dp,3000))Fail("작은 창이 열린 채로 플레이 창이 맨 앞에 떴는데 3초 안에 플레이 창으로 바꾸지 않음");
   if(windows.Text!="시험용 게임 창 D"||!ReferenceEquals(Peek("autoWindow"),windows.SelectedItem))Fail("고른 항목의 이름이 다르거나 앱이 고른 것으로 남지 않음");
   StillFront();
   if(Logged("시험용 게임 창 D")!=loggedD+1)Fail("진단 기록에 game-window 줄이 한 번 남지 않음");
   Pass("작은 창을 먼저 띄운 게임: 맨 앞의 플레이 창이 최소화돼 있으면 옮기지 않고, 그 창이 되살아나면 3초 안에 플레이 창으로 바꿈. 진단 기록에 한 줄. 앞 창은 그대로");

   current="7. 최소화한 게임 창";
   var epoch=Peek("epoch");int loggedAll=Logged("시험용 게임 창 D")+Logged("시험용 게임 창 D 작은 창");
   ShowWindow(dp,7);   // SW_SHOWMINNOACTIVE: 활성화하지 않고 최소화
   if(!await Until(()=>IsIconic(dp),2000))Fail("플레이 창이 최소화되지 않음(시험 준비)");
   SetWindowPos(ds,IntPtr.Zero,0,0,400,300,0x0002|0x0010);   // 같은 게임의 다른 창을 작지 않게 키워 맨 앞에 둔다(자리는 두고 활성화하지 않는다)
   if(!MainForm.MainWindows().TryGetValue(d.Id,out var mtop)||mtop!=ds)Fail("같은 게임의 다른 창이 맨 앞 창이 되지 않음(시험 준비)");
   await Task.Delay(2500);
   if(Selected()!=dp)Fail("최소화한 게임 창을 같은 게임의 다른 창으로 바꿈");
   if(!Equals(Peek("epoch"),epoch))Fail("최소화한 동안 게임 창을 다시 골라 인식을 지움(epoch 바뀜)");
   if(Logged("시험용 게임 창 D")+Logged("시험용 게임 창 D 작은 창")!=loggedAll)Fail("최소화한 동안 진단 기록에 game-window 줄이 남음");
   StillFront();
   Pass("고른 게임 창을 최소화하면 같은 게임의 다른 창이 맨 앞에 있고 작지 않아도 바꾸지 않고 다시 고르지도 않음(인식을 지우지 않음). 앞 창은 그대로");

   current="8. 같은 창으로 목록 다시 만들기";
   ShowWindow(dp,4);SetWindowPos(dp,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0010);   // 플레이 창을 되살려 맨 앞에 둔다(활성화하지 않는다)
   if(IsIconic(dp)||!MainForm.MainWindows().TryGetValue(d.Id,out var rtop)||rtop!=dp)Fail("되살린 플레이 창이 맨 앞 창이 되지 않음(시험 준비)");
   await Task.Delay(1500);
   if(Selected()!=dp)Fail("되살린 플레이 창을 그대로 두지 않음");
   var before8=windows.SelectedItem;var epoch8=(int)Peek("epoch")!;int logged8=Logged("시험용 게임 창 D")+Logged("시험용 게임 창 D 작은 창");
   bool changed=(bool)typeof(MainForm).GetMethod("ListWindows",Flags)!.Invoke(app,new object?[]{d.Id,true,null})!;   // 따라가기와 같은 인자
   if(changed||Selected()!=dp||ReferenceEquals(before8,windows.SelectedItem))Fail("따라가기의 목록 다시 만들기가 같은 창을 새 항목으로 고르지 않았거나 바뀐 것으로 침");
   if((int)Peek("epoch")!!=epoch8)Fail("따라가기가 같은 창을 다시 골랐는데 인식을 지움(epoch 바뀜)");
   Call("RefreshWindows");   // '목록 갱신'
   if(Selected()!=dp)Fail("목록 갱신이 게임의 창을 고르지 않음");
   if((int)Peek("epoch")!!=epoch8+1)Fail("'목록 갱신'이 같은 창을 다시 고를 때 전처럼 인식을 처음부터 한 번 하지 않음");
   if(Logged("시험용 게임 창 D")+Logged("시험용 게임 창 D 작은 창")!=logged8)Fail("진단 기록에 game-window 줄이 남음");
   StillFront();
   Pass("따라가기가 목록을 다시 만들어 같은 창을 고르면 인식을 지우지 않고 기록도 남기지 않음. '목록 갱신'은 전처럼 같은 창이어도 인식을 처음부터 한 번. 앞 창은 그대로");

   current="9. 확인한 뒤 바뀐 맨 앞 창";
   SetWindowPos(ds,IntPtr.Zero,0,0,64,64,0x0002|0x0010);   // 작은 창을 다시 작게 해 맨 앞에 둔다(자리는 두고 활성화하지 않는다)
   if(!MainForm.MainWindows().TryGetValue(d.Id,out var stop)||stop!=ds)Fail("작은 창이 맨 앞 창이 되지 않음(시험 준비)");
   Call("RefreshWindows");
   if(Selected()!=ds||!ReferenceEquals(Peek("autoWindow"),windows.SelectedItem))Fail("목록 갱신이 맨 앞의 작은 창을 고르지 않음(시험 준비)");
   await Task.Delay(1500);
   if(Selected()!=ds)Fail("플레이 창이 뒤에 있는데 작은 창을 바꿈(시험 준비)");
   bool armed=true;int raced=0;
   app.ReadWindows=()=>{var read=MainForm.MainWindows();if(armed&&read.TryGetValue(d.Id,out var top)&&top==dp){armed=false;raced++;SetWindowPos(ds,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0010);}return read;};   // 플레이 창이 맨 앞인 목록을 읽은 바로 뒤에 작은 창을 맨 앞에 올린다
   int logged9=Logged("시험용 게임 창 D");
   try
   {
    SetWindowPos(dp,IntPtr.Zero,0,0,0,0,0x0001|0x0002|0x0010);   // 플레이 창을 맨 앞에(활성화하지 않는다)
    if(!await Until(()=>raced==1,3000))Fail("3초 안에 따라가기가 플레이 창이 맨 앞인 목록을 읽지 않음");
    await Task.Delay(300);
    if(!MainForm.MainWindows().TryGetValue(d.Id,out var after)||after!=ds)Fail("목록을 읽은 뒤 작은 창이 맨 앞으로 오지 않음(시험 준비)");
    if(Selected()!=dp)Fail("확인한 뒤 맨 앞 창이 바뀌자 확인한 플레이 창이 아닌 창을 고름");
    if(windows.Text!="시험용 게임 창 D"||!ReferenceEquals(Peek("autoWindow"),windows.SelectedItem))Fail("고른 항목의 이름이 다르거나 앱이 고른 것으로 남지 않음");
    if(Logged("시험용 게임 창 D")!=logged9+1)Fail("진단 기록에 game-window 줄이 한 번 남지 않음");
    await Task.Delay(1500);
    if(Selected()!=dp)Fail("확인해 고른 플레이 창을 다음 확인에서 다시 바꿈");
   }
   finally{app.ReadWindows=MainForm.MainWindows;}
   StillFront();
   Pass("따라가기가 맨 앞 창을 확인한 바로 뒤에 맨 앞 창이 바뀌어도 확인한 플레이 창을 고름. 진단 기록에 한 줄. 다음 확인에서도 그대로. 앞 창은 그대로");

   current="10. 코드로 넣은 창";
   var fake=Activator.CreateInstance(typeof(MainForm).GetNestedType("WindowItem",BindingFlags.NonPublic)!,new IntPtr(1),"시험용 가짜 창")!;
   windows.Items.Add(fake);windows.SelectedItem=fake;await Task.Delay(2500);
   if(Selected()!=new IntPtr(1))Fail("코드로 넣은 창을 바꿈");
   Pass("코드로 넣은 창(다른 개발용 검사의 가짜 게임 창)은 게임이 켜져 있어도 바꾸지 않음");
   steps.Add("앞에 둔 창: "+string.Join(", ",fronts));
  }

  using var start=new System.Windows.Forms.Timer(){Interval=200};using var expiry=new System.Windows.Forms.Timer(){Interval=60000};
  start.Tick+=async(_,_)=>{start.Stop();try{await Flow();done=true;}catch(Exception e){error=(e as TargetInvocationException)?.InnerException??e;}finally{expiry.Stop();app.Close();}};
  expiry.Tick+=(_,_)=>{expiry.Stop();error??=new StepFailed(current,"60초 안에 끝나지 않음(시간 초과)");app.Close();};
  try{start.Start();expiry.Start();Application.Run(app);}
  finally{foreach(var p in started){End(p);p.Dispose();}}
  if(!done&&error==null)error=new StepFailed(current,"끝까지 가지 못하고 창이 닫힘");
  File.WriteAllText(resultPath,JsonSerializer.Serialize(new{passed=error==null,steps,failed_step=error==null?null:(error as StepFailed)?.Step??current,error=error?.Message},
   new JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
  if(error!=null)throw error;
 }
}

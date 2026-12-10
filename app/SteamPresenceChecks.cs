using System.Diagnostics;
using Microsoft.Win32;
namespace LadderRecords;
// Steam 이 디맥을 "실행 중"으로 보는지를 이 PC 의 실제 Steam 으로 본다(--steam-presence-check).
// 이 프로그램은 Steam 에 직접 접속하지 않고, 게임이 켜져 있는 동안만 사는 자식 프로세스(SteamReader)가 접속한다. 여기서는 게임 자리에 잠만 자는 프로세스를 세우고, 자식은 진짜를 쓴다.
// Steam 은 게임마다 실행 표시를 레지스트리(HKCU\Software\Valve\Steam\Apps\960170 의 Running)에 적는다. 그 값을 읽기만 한다.
// 차례: ① 게임이 꺼져 있으면 자식을 띄우지 않고 표시가 0 인 채인가 ② 게임이 켜지면 자식이 접속하고 표시가 1 이 되는가(이 PC 에서 표시로 확인할 수 있는지)
//       ③ 게임이 끝나면 자식이 스스로 끝나고, 이 프로그램이 켜져 있는 채로 표시가 0 으로 돌아오는가 ④ 게임을 바로 다시 켜도 ②·③ 이 같은가
//       ⑤ 제품이 하는 그대로 게임을 프로세스 이름으로 찾을 때에도 ②·③ 이 같은가(이 실행 파일을 게임의 이름으로 복사해 세운다)
// ②~⑤ 동안 몇 초쯤 Steam 에 디맥이 실행 중으로 뜬다. 게임이 켜져 있으면 돌리지 않는다. 결과는 steam-presence-validation.txt
static class SteamPresenceChecks
{
 const string Key=@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\960170";
 static int Running()=>Registry.GetValue(Key,"Running",null) is int value?value:-1;
 public static void Run()
 {
  var notes=new List<string>();
  void Done()=>File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"steam-presence-validation.txt"),string.Join("\n",notes));
  bool Wait(Func<bool> done,int ms){var until=DateTime.UtcNow.AddMilliseconds(ms);while(DateTime.UtcNow<until){if(done())return true;Thread.Sleep(100);}return done();}
  var real=Process.GetProcessesByName("DJMAX RESPECT V");bool playing=real.Length>0;foreach(var process in real)process.Dispose();
  if(playing){notes.Add("SKIP: 게임이 켜져 있어 볼 수 없다. 게임을 끈 뒤에 다시 돌린다");Done();return;}
  int before=Running();notes.Add($"INFO: 시작할 때 Steam 의 실행 표시(Running) = {before} (-1 은 값이 없음)");
  if(before!=0){notes.Add("SKIP: 실행 표시가 0 이 아니다(Steam 이 없거나, 다른 것이 디맥의 번호로 접속해 있다). 볼 수 없다");Done();return;}

  var stands=new List<Process>();
  string named=Path.Combine(AppContext.BaseDirectory,"DJMAX RESPECT V.exe");
  // 게임을 한 번 켰다 끈다. start 는 게임 자리의 프로세스를 세우고, ended 는 그것을 끝낸 뒤에 부른다. 접속하지 못했으면 false
  bool Round(SteamPresence presence,string label,Func<Process> start,Action ended)
  {
   var stand=start();stands.Add(stand);
   var joined=presence.Read();bool connected=Wait(()=>{joined=presence.Read();return presence.Connected&&joined.Available;},20000);   // 자식이 살아 있고, 그것이 Steam 에서 읽은 상태를 보냈다
   int reader=presence.ReaderId;
   if(!connected){notes.Add($"SKIP: {label}Steam 에 접속하지 못해 나머지를 볼 수 없다: {joined.Detail}");return false;}
   bool shown=Wait(()=>Running()==1,10000);
   notes.Add($"INFO: {label}자식이 디맥의 번호로 접속함. 받은 상태 글 '{joined.Detail}'. Steam 의 실행 표시가 1 이 됨 = {shown}");

   // 게임이 끝난다. 표시가 돌아올 때까지 Read 를 부르지 않는다: 자식은 스스로 끝나야 한다(감지를 중지해 둔 때와 같다)
   var watch=Stopwatch.StartNew();stand.Kill();ended();
   bool gone=Wait(()=>SteamReaderTests.Gone(reader),5000);
   notes.Add($"{(gone?"PASS":"FAIL")}: {label}게임이 끝나면 자식이 스스로 끝난다({watch.Elapsed.TotalSeconds:0.0}초)");
   if(shown){bool cleared=Wait(()=>Running()==0,20000);notes.Add($"{(cleared?"PASS":"FAIL")}: {label}이 프로그램이 켜져 있는 채로 Steam 의 실행 표시가 0 으로 돌아온다(게임이 끝난 뒤 {watch.Elapsed.TotalSeconds:0.0}초, 표시 {Running()})");}
   else notes.Add($"INFO: {label}이 PC 에서는 접속해도 실행 표시가 1 이 되지 않았다. 표시가 돌아오는지는 이 값으로 확인하지 못했다");
   var after=presence.Read();
   notes.Add($"{(after.Detail==SteamPresence.WaitingText&&!presence.Connected?"PASS":"FAIL")}: {label}그 뒤 주 프로그램은 '{SteamPresence.WaitingText}'로 답하고 자식이 없다(상태 글 '{after.Detail}')");
   return true;
  }
  try
  {
   int game=0;
   using(var presence=new SteamPresence{FindGame=_=>game})
   {
    var idle=presence.Read();Thread.Sleep(3000);presence.Read();
    notes.Add($"{(idle.Detail==SteamPresence.WaitingText&&!presence.Connected&&Running()==0?"PASS":"FAIL")}: 게임이 꺼져 있으면 자식을 띄우지 않고, 3초 뒤에도 Steam 의 실행 표시가 0 이다(자식 {presence.Connected}, 표시 {Running()}, 상태 글 '{idle.Detail}')");
    Process Stand(){var stand=SteamReaderTests.Idle();game=stand.Id;return stand;}
    if(!Round(presence,"",Stand,()=>game=0)||!Round(presence,"(바로 다시 켠 게임) ",Stand,()=>game=0))return;
   }
   // 제품의 길 그대로: 게임을 프로세스 이름으로 찾고, 바꿔 넣은 것이 없다
   File.Copy(Environment.ProcessPath!,named,true);
   using(var product=new SteamPresence())
   {
    var idle=product.Read();
    notes.Add($"{(idle.Detail==SteamPresence.WaitingText&&!product.Connected?"PASS":"FAIL")}: (이름으로 찾는 게임) 게임이 없으면 자식을 띄우지 않는다(상태 글 '{idle.Detail}')");
    Round(product,"(이름으로 찾는 게임) ",()=>Process.Start(new ProcessStartInfo(named){UseShellExecute=false,ArgumentList={SteamReaderTests.IdleFlag}})!,()=>{});
   }
  }
  finally
  {
   foreach(var stand in stands){try{if(!stand.HasExited){stand.Kill();stand.WaitForExit(5000);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}stand.Dispose();}
   try{File.Delete(named);}catch(IOException){}catch(UnauthorizedAccessException){}
   Done();
  }
 }
}

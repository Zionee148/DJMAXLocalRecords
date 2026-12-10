using System.Diagnostics;
namespace LadderRecords;
// Steam 을 맡는 자식 프로세스(SteamReader)의 수명과 전달을 Steam 없이 본다(--self-test 에 들어 있다).
// 게임 자리에는 잠만 자는 프로세스를 세우고, 자식 자리에는 정해진 곡 정보를 보내는 가짜를 쓴다. 둘 다 이 실행 파일을 개발용 인자로 띄운 것이고, 가짜 자식은 진짜와 같은 본문(SteamReader.Run)으로 돈다.
static class SteamReaderTests
{
 public const string FakeFlag="--steam-reader-fake",IdleFlag="--steam-test-idle",HostFlag="--steam-test-host";
 static readonly SteamChart Chart=new("FREESTYLE","시험 곡 ~試験~ (feat. \"A\\B\")",4,"SC");
 static readonly SteamSnapshot Playing=new(true,Chart,"시험용 곡 정보");
 /// <summary>검사가 쓰는 가짜 프로세스로 켜진 것이면 그 일을 하고 true(Program.Main 의 맨 앞에서 부른다).</summary>
 public static bool Handle(string[] args)
 {
  switch(args[0])
  {
   case IdleFlag:Thread.Sleep(60000);return true;   // 게임 대신 세워 두는 프로세스. 검사가 끝내지 못해도 1분 뒤에 스스로 끝난다
   case FakeFlag:   // 가짜 자식. args[3]: normal 계속 보낸다, crash 몇 번 읽고 죽는다, silent 몇 번 읽고 멈춘다
   {
    string mode=args.Length>3?args[3]:"normal";int count=0;
    SteamReader.Run(args,()=>{count++;if(count>3&&mode=="crash")Environment.Exit(7);if(count>3&&mode=="silent")Thread.Sleep(Timeout.Infinite);return Playing;});
    return true;
   }
   case HostFlag:   // 주 프로그램 대신 세우는 프로세스(args: 게임 번호, 적을 파일, 하는 일). 가짜 자식을 띄우고 그 번호를 파일에 적는다
   {
    // orphan: 검사가 이 프로세스만 죽인다. 가짜 자식에게 주 프로그램의 번호 대신 게임의 번호를 주고(주 프로그램이 끝난 것을 스스로 보지 못한다), 멈추는 자식이라 출력도 쓰지 않는다: 작업 객체만으로 끝나야 한다
    // close: '<적을 파일>.close' 가 생기면 보통의 끝맺음으로 끝난다(자동 업데이트·복구에 넘기고 끝나는 때)
    // tree: 검사가 이 프로세스와 그 자식을 함께 죽인다(업데이트가 방금 켠 새 버전을 되돌릴 때)
    int game=int.Parse(args[1]);string job=args.Length>3?args[3]:"orphan";
    using var presence=new SteamPresence{FindGame=_=>game,StartReader=id=>job=="orphan"?SteamPresence.Launch(FakeFlag,id,game,"silent"):SteamPresence.Launch(FakeFlag,id,Environment.ProcessId,"normal"),SilentMs=600000};
    presence.Read();File.WriteAllText(args[2],$"{presence.ReaderId} {presence.Bound}");
    for(int waited=0;waited<60000&&!(job=="close"&&File.Exists(args[2]+".close"));waited+=50)Thread.Sleep(50);
    return true;
   }
  }
  return false;
 }
 public static Process Idle()=>Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,ArgumentList={IdleFlag}})!;
 public static bool Gone(int id){try{using var process=Process.GetProcessById(id);return process.HasExited;}catch(ArgumentException){return true;}catch(InvalidOperationException){return true;}catch(System.ComponentModel.Win32Exception){return false;}}
 public static void Run()
 {
  void Check(bool ok,string name){if(!ok)throw new Exception(name);}
  bool Wait(Func<bool> done,int ms){long until=Environment.TickCount64+ms;while(Environment.TickCount64<until){if(done())return true;Thread.Sleep(30);}return done();}
  var stands=new List<Process>();var hosts=new List<(Process Host,string Note)>();
  Process Stand(){var stand=Idle();stands.Add(stand);return stand;}
  void End(Process stand){stand.Kill();stand.WaitForExit(5000);}
  try
  {
   // 한 줄로 적은 상태는 그대로 되읽힌다(한글·한자·따옴표·역슬래시가 든 곡 이름도)
   Check(SteamReader.Parse(SteamReader.Line(Playing))==Playing&&SteamReader.Parse(SteamReader.Line(SteamReader.Failed))==SteamReader.Failed&&SteamReader.Parse("{")==null,"Steam reader line round trip");
   int game=0;string mode="normal";bool lookupFails=false;
   SteamPresence New(int retry,int silent)=>new(){FindGame=_=>lookupFails?throw new InvalidOperationException("조회 실패(시험)"):game,StartReader=id=>SteamPresence.Launch(FakeFlag,id,Environment.ProcessId,mode),RetryMs=retry,SilentMs=silent};

   using(var presence=New(5000,15000))
   {
    // 게임이 켜지면 자식을 띄우고(첫 소식 전에는 '연결 중'), 그것이 보낸 곡 정보를 답한다
    var first=Stand();game=first.Id;
    Check(presence.Read()==SteamReader.Connecting&&presence.Connected,"Steam reader starts when the game is on");
    Check(Wait(()=>presence.Read()==Playing,10000),"Steam reader's chart arrives");
    Check(presence.Bound,"Steam reader is bound to the job");
    int reader=presence.ReaderId;
    // 게임이 켜져 있는지 알아내지 못해도 살아 있는 자식을 끝내지 않는다
    lookupFails=true;Thread.Sleep(1200);Check(presence.Read()==Playing&&presence.ReaderId==reader,"Steam reader survives a failed game lookup");lookupFails=false;
    // 게임이 끝나면 자식이 스스로 끝난다(주 프로그램이 Read 를 부르지 않아도: 감지를 중지해 둔 때가 그렇다)
    End(first);game=0;
    Check(Wait(()=>Gone(reader),3000),"Steam reader ends by itself when the game ends");
    Check(presence.Read() is {Available:true,Chart:null,Detail:SteamPresence.WaitingText}&&!presence.Connected,"Waiting again after the game ends");
    // 게임을 바로 다시 켜면 새 자식이 뜨고 곡 정보를 다시 받는다
    var second=Stand();game=second.Id;
    Check(Wait(()=>presence.Read()==Playing,10000),"Steam reader comes back with the game");
    int again=presence.ReaderId;Check(again!=0&&again!=reader,"A new reader for the new game");
    // 게임이 켜진 채 프로세스 번호가 바뀌면(주 프로그램이 보기 전에 껐다 켠 것) 옛 자식을 끝내고 새 게임의 자식을 띄운다. second 는 아직 살아 있어 옛 자식은 스스로 끝나지 않는다
    var third=Stand();game=third.Id;
    Check(Wait(()=>{presence.Read();int now=presence.ReaderId;return now!=0&&now!=again;},5000)&&Gone(again),"Steam reader follows a restarted game");
    Check(Wait(()=>presence.Read()==Playing,10000),"Steam reader's chart arrives from the restarted game");
    // 주 프로그램이 끝날 때에는 자식이 끝난 것을 확인하고 돌아온다(게임은 켜져 있다)
    int last=presence.ReaderId;presence.Dispose();Check(last!=0&&Gone(last),"Steam reader is gone when the program closes");
   }

   // 자식이 죽으면(게임은 켜져 있다) 연결 실패로 답하고, 잇달아 띄우지 않으며, 조금 뒤에 다시 띄운다
   {
    var stand=Stand();game=stand.Id;mode="crash";
    using var presence=New(5000,15000);
    presence.Read();int crashed=presence.ReaderId;
    Check(crashed!=0&&Wait(()=>Gone(crashed),4000),"Fake reader crashes");
    mode="normal";
    Check(presence.Read()==SteamReader.Failed&&presence.ReaderId==0,"Failure is told when the reader died");
    Thread.Sleep(300);Check(presence.Read()==SteamReader.Failed&&presence.ReaderId==0,"The reader is not started again at once");
    Check(Wait(()=>presence.Read()==Playing,15000)&&presence.ReaderId!=crashed,"The reader is started again after a while");
   }

   // 자식이 멈추면(소식이 끊김) 끝내고 연결 실패로 답한 뒤 다시 띄운다
   {
    var stand=Stand();game=stand.Id;mode="silent";
    using var presence=New(500,4000);
    Check(Wait(()=>presence.Read()==Playing,10000),"Silent fake reader starts");
    int stuck=presence.ReaderId;mode="normal";
    Check(Wait(()=>presence.Read()==SteamReader.Failed,8000)&&Gone(stuck),"A silent reader is ended");
    Check(Wait(()=>presence.Read()==Playing,10000)&&presence.ReaderId!=stuck,"The reader is started again after a silent one");
   }

   // 아래 셋은 주 프로그램 대신 세운 프로세스(HostFlag)로 본다. Host 는 그것을 켜고, 그것이 띄운 가짜 자식의 번호를 받는다
   (Process Host,int Reader,string Note) Host(string job)
   {
    var stand=Stand();string note=Path.Combine(Path.GetTempPath(),"djmax-steam-host-"+Guid.NewGuid().ToString("N")+".txt");
    string? Note(){try{return File.Exists(note)?File.ReadAllText(note):null;}catch(IOException){return null;}}
    var host=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,ArgumentList={HostFlag,stand.Id.ToString(),note,job}})!;hosts.Add((host,note));
    Check(Wait(()=>Note() is {Length:>0},15000),"Host writes its reader: "+job);
    var parts=Note()!.Split(' ');int reader=int.Parse(parts[0]);
    Check(reader!=0&&parts[1]=="True","Host's reader is bound to the job: "+job);
    return (host,reader,note);
   }
   var paths=new UpdatePaths(AppContext.BaseDirectory);   // 자동 업데이트·복구가 '프로그램이 켜져 있는가'를 보는 것(프로그램 폴더의 실행 파일로 켜진 다른 프로세스들)
   // 주 프로그램이 끝맺음 없이 죽어도 자식이 남지 않는다(작업 객체)
   {
    var (host,orphan,_)=Host("orphan");
    Thread.Sleep(1500);Check(!Gone(orphan),"Host's reader is alive while the host is");
    host.Kill();host.WaitForExit(5000);
    Check(Wait(()=>Gone(orphan),5000),"Steam reader ends when the program is killed");
   }
   // 주 프로그램이 보통으로 끝나면(자동 업데이트·복구에 넘기고 끝나는 때), 끝난 것이 보이는 그때에 자식은 이미 없다: 넘겨받은 쪽은 기다리지 않고 곧바로 '프로그램이 켜져 있는가'를 본다
   {
    var (host,child,note)=Host("close");
    Check(paths.Running().Contains(child),"A live reader counts as the program running");
    File.WriteAllText(note+".close","");Check(host.WaitForExit(10000),"Host closes");
    Check(!paths.Running().Contains(child)&&Gone(child),"Steam reader is gone as soon as the program has closed");
   }
   // 업데이트가 방금 켠 새 버전을 되돌리려고 죽일 때(UpdateProgram: 자식까지 함께 끝내고, 프로그램이 켜져 있지 않게 될 때까지 3초까지 기다린다)
   {
    var (host,child,_)=Host("tree");
    host.Kill(true);host.WaitForExit(10000);
    Check(Wait(()=>!paths.Running().Contains(child),3000)&&Gone(child),"Steam reader ends with the program when the update takes it back");
   }
  }
  finally
  {
   foreach(var (host,note) in hosts){try{if(!host.HasExited)host.Kill(true);}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}catch(AggregateException){}host.Dispose();foreach(string file in new[]{note,note+".close"})try{File.Delete(file);}catch(IOException){}}
   foreach(var stand in stands){try{if(!stand.HasExited)stand.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}stand.Dispose();}
  }
 }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
namespace LadderRecords;
record SteamChart(string Mode,string Name,int Button,string Pattern){public string Key=>$"{Mode}|{Name}|{Button}|{Pattern}";}
record SteamSnapshot(bool Available,SteamChart? Chart,string Detail);
// 주 프로그램이 곡 정보를 얻는 곳. 주 프로그램은 Steam 에 접속하지 않는다.
// 디맥의 게임 번호로 Steam 에 접속한 프로세스가 살아 있는 동안 Steam 은 디맥을 실행 중으로 본다. 접속을 끊어도 그 프로세스가 끝나기 전에는 풀리지 않는다.
// 그래서 접속과 읽기는 게임이 켜져 있는 동안만 사는 자식 프로세스(SteamReader)에 맡기고, 여기서는 그것을 띄우고 그것이 보낸 마지막 상태를 답한다.
// 자식이 남으면 실행 표시도 남는다. 자식은 게임이 끝나면 스스로 끝나고(감지를 중지해 Read 가 불리지 않는 동안에도), 여기서도 게임이 꺼진 것을 보면 끝내며,
// 이 프로그램이 끝날 때에는 끝난 것을 확인하고, 이 프로그램이 죽으면 Windows 가 끝낸다(작업 객체).
class SteamPresence:IDisposable
{
 public const string WaitingText="게임 실행 대기";
 /// <summary>게임 프로세스의 번호(없으면 0). 인자는 지금 따라가고 있는 번호(없으면 0): 그 프로세스가 아직 있으면 그 번호를 그대로 답한다.</summary>
 internal Func<int,int> FindGame=Find;
 /// <summary>자식을 띄운다. 인자는 게임 프로세스의 번호. 검사는 Steam 을 쓰지 않는 것으로 바꿔 넣는다.</summary>
 internal Func<int,Process> StartReader=id=>Launch(SteamReader.Flag,id,Environment.ProcessId);
 /// <summary>자식이 죽었을 때 다시 띄우기까지의 간격과, 자식에게서 소식이 끊겼을 때 멈춘 것으로 보는 시간(ms).</summary>
 internal int RetryMs=5000,SilentMs=15000;
 sealed class Feed{public volatile SteamSnapshot? Latest;public long HeardAt;}   // 자식 하나가 보낸 것. 자식마다 따로 둔다(끝낸 자식의 늦은 줄이 새 자식의 것에 섞이지 않게)
 Process? reader;Feed? feed;int readerGame;long retryAt;IntPtr job;
 int game;long gameCheckedAt=long.MinValue;
 internal static int Find(int following)   // 게임 창 따라가기도 쓴다(MainForm.GameWindow.cs)
 {
  var found=Process.GetProcessesByName("DJMAX RESPECT V");
  try
  {
   int first=0;
   foreach(var process in found)
   {
    bool ended=false;try{ended=process.HasExited;}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}   // 물어볼 수 없으면 켜져 있는 것으로 친다
    if(ended)continue;
    if(process.Id==following)return following;
    if(first==0)first=process.Id;
   }
   return first;
  }
  finally{foreach(var process in found)process.Dispose();}
 }
 // 게임 프로세스가 있는지는 1초에 한 번만 본다(Read 는 0.1초마다 불린다). 알아내지 못한 때에는 직전의 판단을 그대로 둔다:
 // 자식이 살아 있으면 그 게임이 켜져 있는 것으로 치고(한 번의 실패로 끝내지 않는다), 자식이 없으면 꺼져 있는 것으로 쳐서 띄우지 않고 다음에 다시 본다
 int Game(long now){if(gameCheckedAt==long.MinValue||now-gameCheckedAt>=1000){gameCheckedAt=now;try{game=FindGame(readerGame);}catch{game=reader!=null?readerGame:0;}}return game;}
 /// <summary>자식이 살아 있는가(검사가 본다). 자식이 살아 있는 동안 Steam 은 디맥을 실행 중으로 본다.</summary>
 internal bool Connected=>ReaderId!=0;
 /// <summary>살아 있는 자식의 프로세스 번호(없으면 0. 검사가 본다).</summary>
 internal int ReaderId{get{try{return reader is {HasExited:false}?reader.Id:0;}catch(InvalidOperationException){return 0;}}}
 /// <summary>자식이 작업 객체에 묶였는가(검사가 본다).</summary>
 internal bool Bound{get;private set;}
 public SteamSnapshot Read()
 {
  long now=Environment.TickCount64;
  if(reader is {HasExited:true}){Drop();gameCheckedAt=long.MinValue;}   // 자식이 끝났다(게임이 끝났거나, 자식이 죽었다). 어느 쪽인지 게임을 바로 다시 본다
  int on=Game(now);
  if(on==0){Stop();retryAt=0;return new(true,null,WaitingText);}
  if(reader!=null&&readerGame!=on){Stop();retryAt=0;}   // 게임이 꺼졌다 다시 켜졌다: 새 게임을 따라갈 자식을 새로 띄운다
  if(reader==null)
  {
   if(now<retryAt)return SteamReader.Failed;   // 띄운 지 얼마 안 된 자식이 죽었다. 잇달아 띄우지 않는다
   retryAt=now+RetryMs;
   try{Begin(on,now);}catch(Exception){Stop();return SteamReader.Failed;}
  }
  var heard=feed!;
  if(now-Volatile.Read(ref heard.HeardAt)>SilentMs){Stop();return SteamReader.Failed;}   // 자식이 멈췄다: 끝내고, 다음에 다시 띄운다
  return heard.Latest??SteamReader.Connecting;
 }
 void Begin(int gameId,long now)
 {
  var process=StartReader(gameId);var mine=new Feed{HeardAt=now};
  reader=process;readerGame=gameId;feed=mine;
  Bind(process);
  new Thread(()=>
  {
   try{while(process.StandardOutput.ReadLine() is {} line)if(SteamReader.Parse(line) is {} snapshot){mine.Latest=snapshot;Volatile.Write(ref mine.HeardAt,Environment.TickCount64);}}
   catch(IOException){}catch(ObjectDisposedException){}catch(InvalidOperationException){}
  }){IsBackground=true,Name="SteamReader"}.Start();
 }
 // 자식을 끝내고, 끝난 것을 확인한 뒤에 돌아온다. 자동 업데이트·복구는 이 프로그램이 끝난 뒤에 실행 파일을 바꾸는데, 그때 자식이 남아 있으면 그 파일이 잠겨 있고 '프로그램이 실행 중'으로 보인다
 void Stop()
 {
  if(reader==null)return;
  try{if(!reader.HasExited){reader.Kill();reader.WaitForExit(3000);}}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
  Drop();
 }
 void Drop(){reader?.Dispose();reader=null;feed=null;readerGame=0;Bound=false;}
 /// <summary>이 실행 파일을 자식으로 띄우고 그 표준 출력을 받는다. 인자는 차례로 flag, 게임 프로세스의 번호, 주 프로그램의 프로세스 번호(owner), more.</summary>
 internal static Process Launch(string flag,int gameId,int owner,params string[] more)
 {
  var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,WorkingDirectory=AppContext.BaseDirectory};
  start.ArgumentList.Add(flag);start.ArgumentList.Add(gameId.ToString());start.ArgumentList.Add(owner.ToString());foreach(string value in more)start.ArgumentList.Add(value);
  return Process.Start(start)??throw new InvalidOperationException("곡 정보를 읽는 프로세스를 시작하지 못했습니다.");
 }
 // 작업 객체: 이 프로그램이 어떻게 끝나든(강제 종료 포함) 이 프로그램이 쥔 핸들이 닫히면 Windows 가 그 안의 자식을 끝낸다. 묶지 못해도 자식은 이 프로그램이 끝난 것을 스스로 보고 끝난다
 [StructLayout(LayoutKind.Sequential)]struct BasicLimits{public long PerProcessUserTimeLimit,PerJobUserTimeLimit;public uint LimitFlags;public UIntPtr MinimumWorkingSetSize,MaximumWorkingSetSize;public uint ActiveProcessLimit;public UIntPtr Affinity;public uint PriorityClass,SchedulingClass;}
 [StructLayout(LayoutKind.Sequential)]struct IoCounters{public ulong ReadOperations,WriteOperations,OtherOperations,ReadTransfer,WriteTransfer,OtherTransfer;}
 [StructLayout(LayoutKind.Sequential)]struct ExtendedLimits{public BasicLimits Basic;public IoCounters Io;public UIntPtr ProcessMemoryLimit,JobMemoryLimit,PeakProcessMemoryUsed,PeakJobMemoryUsed;}
 const int ExtendedLimitInformation=9;const uint KillOnJobClose=0x2000;
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr CreateJobObject(IntPtr security,string? name);
 [DllImport("kernel32.dll")]static extern bool SetInformationJobObject(IntPtr job,int kind,ref ExtendedLimits info,int size);
 [DllImport("kernel32.dll")]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
 [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
 void Bind(Process process)
 {
  try
  {
   if(job==IntPtr.Zero)
   {
    var made=CreateJobObject(IntPtr.Zero,null);if(made==IntPtr.Zero)return;
    var limits=new ExtendedLimits();limits.Basic.LimitFlags=KillOnJobClose;
    if(!SetInformationJobObject(made,ExtendedLimitInformation,ref limits,Marshal.SizeOf<ExtendedLimits>())){CloseHandle(made);return;}
    job=made;
   }
   Bound=AssignProcessToJobObject(job,process.Handle);
  }
  catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
 }
 internal static string NormalizePattern(string value)=>value.Trim().ToUpperInvariant() switch
 {
  "NM" or "NORMAL"=>"NORMAL",
  "HD" or "HARD"=>"HARD",
  "MX" or "MAXIMUM"=>"MAXIMUM",
  "SC"=>"SC",
  _=>""
 };
 public void Dispose(){Stop();if(job!=IntPtr.Zero){CloseHandle(job);job=IntPtr.Zero;}}
}
static class SteamSongs
{
 internal static string Clean(string text)=>Regex.Replace(text.Normalize(NormalizationForm.FormKC).ToUpperInvariant(),@"[^\p{L}\p{N}]","");
 internal static string Alias(string text){string key=Clean(text);return key is "GREGORIUSISYMPHONY" or "GREGORIUSSYMPHONY"?"GREGORIUSSYMPHONY":key;}
 public static List<Song> Find(Catalog catalog,SteamChart chart){
  bool Valid(Song song)=>song.Charts.Contains(new(chart.Button,chart.Pattern));
  var exact=catalog.Songs.Where(song=>song.Name.Equals(chart.Name,StringComparison.OrdinalIgnoreCase)&&Valid(song)).ToList();if(exact.Count>0)return exact;
  string key=Alias(chart.Name);var alias=catalog.Songs.Where(song=>Alias(song.Name)==key&&Valid(song)).ToList();if(alias.Count>0)return alias;
  // Steam 이 "(feat. …)"의 가수 이름을 곡 목록과 다른 글자로 줄 때가 있다(곡 목록 "Cata (feat. NC.A)", Steam "Cata (feat. 앤씨아)").
  // 그 부분을 뺀 제목으로 다시 견주되, 곡 목록 전체에서 그 제목인 곡이 하나뿐일 때만 받아들인다(둘 이상이면 어느 곡인지 알 수 없으므로 맞추지 않는다).
  string title=Title(chart.Name);if(title=="")return new();
  var same=catalog.Songs.Where(song=>Title(song.Name)==title).ToList();return same.Count==1&&Valid(same[0])?same:new();
 }
 // "(feat. …)"부터 끝까지를 뺀 제목. 괄호 없이 적힌 것("Wake Up feat.a-m")도 같이 뺀다.
 internal static string Title(string text)=>Clean(Regex.Replace(text,@"[\(\[]?\s*\bfeat\b.*$","",RegexOptions.IgnoreCase));
}

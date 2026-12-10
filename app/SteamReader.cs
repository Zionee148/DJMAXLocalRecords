using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace LadderRecords;
// Steam 접속과 곡 정보 읽기를 맡는 자식 프로세스. 주 프로그램(SteamPresence)이 같은 실행 파일을 `--steam-reader <게임 프로세스 번호> <주 프로그램 프로세스 번호>` 로 띄운다.
// 게임이 끝나면 곧바로 끝난다: 이 프로세스가 끝나야 Steam 이 디맥의 실행 표시를 푼다. 주 프로그램이 끝나도 끝난다.
// 읽은 상태는 표준 출력에 한 줄씩(JSON) 적는다: 바뀌었을 때, 그리고 바뀌지 않아도 0.5초마다(살아 있다는 표시. 주 프로그램은 소식이 오래 끊기면 멈춘 것으로 보고 끝낸다).
// 창·설정·개인 파일을 건드리지 않는다(Program.Main 의 맨 앞에서 갈라진다).
static class SteamReader
{
 public const string Flag="--steam-reader";
 const int PollMs=50,BeatMs=500,LookMs=250;
 public static readonly SteamSnapshot Connecting=new(false,null,"스팀 연결 중"),Failed=new(false,null,"스팀 연결 실패 · 잠시 뒤 다시 연결합니다");
 [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
 [DllImport("kernel32.dll")]static extern bool TerminateProcess(IntPtr process,uint code);
 // 곧바로 끝낸다. 보통의 끝맺음(Steam 연동 파일의 뒷정리 등)을 거치지 않는다: 그것이 멈추면 이 프로세스가 남고, 실행 표시도 남는다
 static void End(uint code)=>TerminateProcess(GetCurrentProcess(),code);
 public static string Line(SteamSnapshot snapshot)=>JsonSerializer.Serialize(snapshot);
 public static SteamSnapshot? Parse(string line){try{return JsonSerializer.Deserialize<SteamSnapshot>(line);}catch(JsonException){return null;}catch(NotSupportedException){return null;}}
 /// <summary>자식 프로세스의 본문. read 는 한 번 읽기(검사는 Steam 을 쓰지 않는 것을 넣는다). 끝나는 값: 0 게임이 끝남, 1 오류, 2 주 프로그램이 끝남(받는 쪽이 닫힘), 3 인자가 틀림.</summary>
 public static void Run(string[] args,Func<SteamSnapshot>? read=null)
 {
  if(args.Length<3||!int.TryParse(args[1],out int game)||!int.TryParse(args[2],out int owner)){End(3);return;}
  Watch(game,0);Watch(owner,2);
  try
  {
   var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
   output.WriteLine(Line(Connecting));   // Steam 접속이 오래 걸려도 살아 있다는 것부터 알린다
   read??=new SteamLink().Read;
   string? sent=null;long sentAt=0;
   while(true)
   {
    string line=Line(read());long now=Environment.TickCount64;
    if(line!=sent||now-sentAt>=BeatMs){output.WriteLine(line);sent=line;sentAt=now;}
    Thread.Sleep(PollMs);
   }
  }
  catch(IOException){End(2);}
  catch(Exception){End(1);}
 }
 // 그 프로세스가 끝나면 이 프로세스를 곧바로 끝낸다. 끝나기를 직접 기다리고, 기다릴 수 없는 때(그 프로세스의 핸들을 얻지 못함)에 대비해 0.25초마다 아직 있는지도 본다
 static void Watch(int id,uint code)
 {
  Process process;string name;
  try{process=Process.GetProcessById(id);name=process.ProcessName;}
  catch(ArgumentException){End(code);return;}catch(InvalidOperationException){End(code);return;}
  new Thread(()=>{try{process.WaitForExit();}catch(System.ComponentModel.Win32Exception){return;}catch(InvalidOperationException){}End(code);}){IsBackground=true}.Start();
  new Thread(()=>{while(true){Thread.Sleep(LookMs);if(!Alive(id,name))End(code);}}){IsBackground=true}.Start();
 }
 static bool Alive(int id,string name)
 {
  try{using var process=Process.GetProcessById(id);return process.ProcessName==name;}
  catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
 }
}
// Steam 에 디맥의 게임 번호로 접속해 자기 계정의 플레이 정보(모드·곡·버튼·난이도)를 읽는다. 자식 프로세스(SteamReader)에서만 쓴다: 접속한 프로세스가 살아 있는 동안 Steam 은 디맥을 실행 중으로 본다
sealed class SteamLink
{
 IntPtr library,friends,user;bool initialized;DateTime retry;
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate int InitCall(IntPtr error);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate IntPtr Accessor();
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate ulong UserId(IntPtr self);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate uint AppId(IntPtr self);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate IntPtr RichValue(IntPtr self,ulong id,[MarshalAs(UnmanagedType.LPUTF8Str)]string key);
 [UnmanagedFunctionPointer(CallingConvention.Cdecl)]delegate void VoidCall();
 T Export<T>(string name) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library,name));
 IntPtr Interface(string prefix,params string[] versions){foreach(var v in versions)if(NativeLibrary.TryGetExport(library,prefix+v,out var address)){var p=Marshal.GetDelegateForFunctionPointer<Accessor>(address)();if(p!=IntPtr.Zero)return p;}throw new Exception("스팀 인터페이스를 사용할 수 없습니다.");}
 static string FindLibrary(){var game=System.Diagnostics.Process.GetProcessesByName("DJMAX RESPECT V").FirstOrDefault();if(game!=null)try{string? exe=game.MainModule?.FileName;if(exe!=null){string path=Path.Combine(Path.GetDirectoryName(exe)!,"DJMAX RESPECT V_Data","Plugins","x86_64","steam_api64.dll");if(File.Exists(path))return path;}}catch{}
  string steam=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam");var roots=new List<string>{steam};string config=Path.Combine(steam,"steamapps","libraryfolders.vdf");if(File.Exists(config))foreach(Match m in Regex.Matches(File.ReadAllText(config),"\"path\"\\s*\"([^\"]+)\""))roots.Add(m.Groups[1].Value.Replace(@"\\",@"\"));foreach(string root in roots){string path=Path.Combine(root,"steamapps","common","DJMAX RESPECT V","DJMAX RESPECT V_Data","Plugins","x86_64","steam_api64.dll");if(File.Exists(path))return path;}throw new Exception("디맥 설치 폴더의 스팀 연동 파일을 찾지 못했습니다.");
 }
 public SteamSnapshot Read(){try{
  if(!initialized){if(DateTime.UtcNow<retry)return new(false,null,"스팀 연결 실패 · 잠시 뒤 다시 연결합니다");retry=DateTime.UtcNow.AddSeconds(5);if(library==IntPtr.Zero)library=NativeLibrary.Load(FindLibrary());Environment.SetEnvironmentVariable("SteamAppId","960170");Environment.SetEnvironmentVariable("SteamGameId","960170");var error=Marshal.AllocHGlobal(1024);try{Marshal.Copy(new byte[1024],0,error,1024);if(Export<InitCall>("SteamAPI_InitFlat")(error)!=0)throw new Exception("스팀 연결 실패: "+Marshal.PtrToStringUTF8(error));}finally{Marshal.FreeHGlobal(error);}initialized=true;friends=Interface("SteamAPI_SteamFriends_v","018","017");user=Interface("SteamAPI_SteamUser_v","023","022","021");var utils=Interface("SteamAPI_SteamUtils_v","010","009");if(Export<AppId>("SteamAPI_ISteamUtils_GetAppID")(utils)!=960170)throw new Exception("스팀 게임 번호가 일치하지 않습니다.");}
  Export<VoidCall>("SteamAPI_RunCallbacks")();ulong id=Export<UserId>("SteamAPI_ISteamUser_GetSteamID")(user);var read=Export<RichValue>("SteamAPI_ISteamFriends_GetFriendRichPresence");string Value(string key)=>Marshal.PtrToStringUTF8(read(friends,id,key))??"";
  string mode=Value("gamemode"),name=Value("songname"),button=Value("keymode"),pattern=SteamPresence.NormalizePattern(Value("difficult"));if(string.IsNullOrWhiteSpace(name))return new(true,null,string.IsNullOrWhiteSpace(mode)?"스팀 플레이 대기":"스팀 플레이 대기 · "+mode);if(mode is not ("FREESTYLE" or "LADDERMATCH" or "OPENMATCH"))return new(true,null,"지원하지 않는 모드: "+mode);if(!Regex.IsMatch(button,@"^[4568]B$"))return new(false,null,"스팀 버튼 정보 확인 중");if(pattern is not ("NORMAL" or "HARD" or "MAXIMUM" or "SC"))return new(false,null,"스팀 난이도 정보 확인 중");return new(true,new(mode,name,int.Parse(button[..1]),pattern),$"스팀: {name} · {button} · {pattern}");
 }catch(Exception){if(initialized){try{Export<VoidCall>("SteamAPI_Shutdown")();}catch{}initialized=false;}retry=DateTime.UtcNow.AddSeconds(5);return new(false,null,"스팀 연결 실패 · 잠시 뒤 다시 연결합니다");}}   // 예외 원문(Steam 의 영어 글 등)은 상태 줄에 보이지 않는다
}

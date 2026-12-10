using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
namespace LadderRecords;
record Hotkey(string Name,Keys Key,uint Modifiers);
/// <summary>Windows 가 그 조합을 받아 주지 않았다(다른 프로그램이 쓰는 중). Index 는 동작의 번호다(0~4 다섯 동작, 5 리절트 등록, 6 밴 점수표)</summary>
sealed class HotkeyTaken:Exception{public int Index{get;}public HotkeyTaken(int index,string message):base(message){Index=index;}}
class Hotkeys:IDisposable
{
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,uint mod,uint key);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
 IntPtr handle;readonly bool enabled;readonly List<int> registered=new();
 public List<Hotkey> Items{get;private set;}=Defaults();
 public static List<Hotkey> Defaults()=>new(){new("등록",Keys.F8,2),new("새로 감지하기",Keys.F9,2),new("저장 확인",Keys.F10,2),new("저장 취소",Keys.F11,2),new("감지 시작",Keys.F12,2)};
 public static string Format(Hotkey k)=>((k.Modifiers&2)!=0?"Ctrl+":"")+((k.Modifiers&1)!=0?"Alt+":"")+((k.Modifiers&4)!=0?"Shift+":"")+k.Key;
 public Hotkeys(IntPtr handle,bool enabled=true){this.handle=handle;this.enabled=enabled;}
 public void Set(List<Hotkey> items){if(items.Count==6)items=items.Skip(2).ToList();if(items.Count==4)items=items.Concat(new[]{Defaults()[4]}).ToList();if(items.Count!=5||items.Select(i=>(i.Key,i.Modifiers)).Distinct().Count()!=5)throw new Exception("단축키가 중복됩니다.");items=items.Select((item,index)=>item with{Name=Defaults()[index].Name}).ToList();var old=Items.ToList();bool restore=registered.Count>0;Clear();UnbindResult();try{Register(items);Items=items;}catch{Clear();if(restore)Register(old);throw;}finally{BindResult();}}
 void Register(List<Hotkey> items){if(!enabled)return;for(int i=0;i<items.Count;i++){if(!RegisterHotKey(handle,102+i,items[i].Modifiers|0x4000,(uint)items[i].Key))throw new HotkeyTaken(i,$"단축키를 등록하지 못했습니다. ‘{items[i].Name}’ 단축키({Format(items[i])})를 다른 프로그램이 사용하고 있습니다. ‘단축키 설정’에서 다른 조합을 골라 주세요.");registered.Add(102+i);}}
 public void Detach(){Clear();UnbindResult();}
 public void Rebind(IntPtr value){Clear();UnbindResult();handle=value;try{Register(Items);}finally{BindResult();}}
 void Clear(){foreach(var id in registered)UnregisterHotKey(handle,id);registered.Clear();}public void Dispose(){Clear();UnbindResult();}
 // 리절트 등록의 키(v1.3.0)는 다섯 동작과 따로 둔다(등록 번호 107): 다섯의 목록과 그 파일(hotkeys.json)은 이 기능이 없는 버전과 같은 모양으로 남는다.
 // 이 키가 다섯 가운데 하나와 같거나 Windows 가 받아 주지 않으면 이 키만 지정하지 않고(Result 가 null) 그 까닭을 ResultOff 에 둔다. 다섯은 그대로다.
 // 다섯을 바꿀 때(Set)마다 이 키를 먼저 풀었다가 다시 건다: 다섯이 이 조합을 가져갈 수 있고, 겹침이 풀리면 이 키가 돌아온다
 public const string ResultName="리절트 등록";const int ResultId=107;
 public static Hotkey ResultDefault()=>new(ResultName,Keys.F7,2);
 Hotkey? resultWanted;bool resultRegistered;
 /// <summary>지금 쓰이는 리절트 등록 키. 지정하지 않았으면 null</summary>
 public Hotkey? Result{get;private set;}
 /// <summary>쓰려던 조합을 지정하지 못한 까닭(단축키 설정 창에 보인다). 지정했거나 사용자가 '지정 안 함'을 골랐으면 null</summary>
 public string? ResultOff{get;private set;}
 public void SetResult(Hotkey? wanted){resultWanted=wanted==null?null:wanted with{Name=ResultName};BindResult();}
 void UnbindResult(){UnbindBan();if(resultRegistered){UnregisterHotKey(handle,ResultId);resultRegistered=false;}Result=null;ResultOff=null;}
 void BindResult(){UnbindResult();try{BindResultKey();}finally{BindBan();}}
 void BindResultKey()
 {
  if(resultWanted is not {} k)return;
  if(Items.FirstOrDefault(i=>i.Key==k.Key&&i.Modifiers==k.Modifiers) is {} same){ResultOff=$"‘{ResultName}’ 단축키({Format(k)})가 ‘{same.Name}’ 단축키와 같아 지정하지 않았습니다. 다른 조합을 선택해 주세요.";return;}
  if(enabled&&!RegisterHotKey(handle,ResultId,k.Modifiers|0x4000,(uint)k.Key)){ResultOff=$"‘{ResultName}’ 단축키({Format(k)})를 다른 프로그램이 사용하고 있어 지정하지 않았습니다. 다른 조합을 선택해 주세요.";return;}
  resultRegistered=enabled;Result=k;
 }
 // 밴 점수표의 키(v1.3.0, 등록 번호 108)도 다섯 동작과 따로 둔다. 다섯이나 리절트 등록과 같거나 Windows 가 받아 주지 않으면 이 키만 지정하지 않는다(Ban 이 null, 까닭은 BanOff).
 // 켜고 끄는 설정은 없다: 리절트 등록처럼 늘 Windows 에 등록한다(쓰지 않으려면 단축키 설정에서 '지정 안 함').
 // 리절트 등록의 키를 풀고 걸 때마다 이 키도 풀었다가 다시 건다(앞의 것들이 이 조합을 가져갈 수 있고, 겹침이 풀리면 이 키가 돌아온다)
 public const string BanName="밴 화면 하드·맥스";const int BanId=108;
 public static Hotkey BanDefault()=>new(BanName,Keys.F6,2);
 Hotkey? banWanted;bool banRegistered;
 /// <summary>밴 점수표 키의 조합. 지정하지 않았으면 null</summary>
 public Hotkey? Ban{get;private set;}
 /// <summary>쓰려던 조합을 지정하지 못한 까닭(단축키 설정 창에 보인다). 지정했거나 사용자가 '지정 안 함'을 골랐으면 null</summary>
 public string? BanOff{get;private set;}
 public void SetBan(Hotkey? wanted){banWanted=wanted==null?null:wanted with{Name=BanName};BindBan();}
 void UnbindBan(){if(banRegistered){UnregisterHotKey(handle,BanId);banRegistered=false;}Ban=null;BanOff=null;}
 void BindBan()
 {
  UnbindBan();
  if(banWanted is not {} k)return;
  var others=Result is {} result?Items.Append(result):Items;
  if(others.FirstOrDefault(i=>i.Key==k.Key&&i.Modifiers==k.Modifiers) is {} same){BanOff=$"‘{BanName}’ 단축키({Format(k)})가 ‘{same.Name}’ 단축키와 같아 지정하지 않았습니다. 다른 조합을 선택해 주세요.";return;}
  if(enabled&&!RegisterHotKey(handle,BanId,k.Modifiers|0x4000,(uint)k.Key)){BanOff=$"‘{BanName}’ 단축키({Format(k)})를 다른 프로그램이 사용하고 있어 지정하지 않았습니다. 다른 조합을 선택해 주세요.";return;}
  banRegistered=enabled;Ban=k;
 }
}
// 송출용 서버(투컴. 송출 PC 가 받아 가는 길)는 OverlayServer.Outer.cs 에 있다
partial class OverlayServer:IDisposable
{
 readonly byte[] titles,html,banHtml;readonly TcpListener listener;byte[] state="{}"u8.ToArray(),ban="{\"open\":false}"u8.ToArray();public int Port{get;}
 volatile PopupFit? popupFit;
 internal PopupFit? PopupFit{get=>popupFit;set=>popupFit=value;}
 public OverlayServer(int port,string[]? songTitles=null){titles=JsonSerializer.SerializeToUtf8Bytes(songTitles??Array.Empty<string>());html=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"overlay.html"));string banPage=Path.Combine(AppContext.BaseDirectory,"ban.html");banHtml=File.Exists(banPage)?File.ReadAllBytes(banPage):Array.Empty<byte>();Port=port;listener=new(IPAddress.Loopback,port);listener.Start();_=Task.Run(Loop);}
 public void Set(object value)=>Volatile.Write(ref state,JsonSerializer.SerializeToUtf8Bytes(value));
 /// <summary>밴 점수표의 상태(v1.3.0): 열렸는가와 다섯 칸. 점수표용 페이지(/ban)가 /ban-state 로 받아 간다</summary>
 public void SetBan(object value)=>Volatile.Write(ref ban,JsonSerializer.SerializeToUtf8Bytes(value));
 async Task Loop(){while(true){TcpClient c;try{c=await listener.AcceptTcpClientAsync();}catch{return;}_=Handle(c);}}
 // 요청 하나에 답한다: /state(지금 상태), /titles(곡 이름 목록), /popup-fit/…(팝업 크기 알림), /fonts/…(오버레이가 쓰는 글꼴), /ban(밴 점수표의 페이지)과 /ban-state(그 상태), 그 밖에는 오버레이 페이지
 async Task Handle(TcpClient c)
 {
  using(c)try
  {
   using var stream=c.GetStream();using var reader=new StreamReader(stream,Encoding.UTF8,false,1024,true);
   string? first=await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
   while(!string.IsNullOrEmpty(await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)))){}
   bool api=first?.StartsWith("GET /state ")==true,catalog=first?.StartsWith("GET /titles ")==true,fit=first?.StartsWith("GET /popup-fit/")==true;
   if(fit)ReadPopupFit(first!);
   if(first?.StartsWith("GET /fonts/")==true)
   {
    var font=Font(first);
    var answer=Encoding.ASCII.GetBytes(font==null?"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
     :$"HTTP/1.1 200 OK\r\nContent-Type: {font.Value.Type}\r\nContent-Length: {font.Value.Bytes.Length}\r\nCache-Control: max-age=86400\r\nConnection: close\r\n\r\n");
    await stream.WriteAsync(answer);if(font!=null)await stream.WriteAsync(font.Value.Bytes);
    return;
   }
   bool banApi=first?.StartsWith("GET /ban-state ")==true,banPage=first?.StartsWith("GET /ban ")==true;
   if(banApi)api=true;   // 상태와 같은 꼴로 답한다(JSON, 지금 시각)
   var bytes=fit?Array.Empty<byte>():catalog?titles:banApi?Volatile.Read(ref ban):api?Volatile.Read(ref state):banPage?banHtml:html;
   var head=Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: {(api||catalog?"application/json":"text/html")}; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\n{(api?NowHeader():"")}Connection: close\r\n\r\n");
   await stream.WriteAsync(head);await stream.WriteAsync(bytes);
  }catch{}
 }
 // 오버레이의 글꼴: 프로그램 창이 쓰는 글꼴 파일(fonts\)과 오버레이만 쓰는 것(fonts\web\)을 이름으로 내준다. 이름은 영문·숫자·점·줄표만 받고 그 두 폴더 밖은 읽지 않는다.
 // 한 번 읽은 파일은 들고 있다(OBS 가 페이지를 다시 열 때마다 디스크를 읽지 않게)
 readonly System.Collections.Concurrent.ConcurrentDictionary<string,(byte[] Bytes,string Type)?> fonts=new();
 (byte[] Bytes,string Type)? Font(string request)
 {
  int end=request.IndexOf(' ',11);return end<0?null:FontNamed(request[11..end]);
 }
 (byte[] Bytes,string Type)? FontNamed(string name)
 {
  if(name.Length is 0 or >64||!name.All(ch=>char.IsAsciiLetterOrDigit(ch)||ch is '.' or '-')||name.Contains(".."))return null;
  string? type=Path.GetExtension(name).ToLowerInvariant() switch{".ttf"=>"font/ttf",".woff2"=>"font/woff2",_=>null};
  if(type==null)return null;
  return fonts.GetOrAdd(name,_=>
  {
   foreach(string folder in new[]{"fonts",Path.Combine("fonts","web")})
   {
    string path=Path.Combine(AppContext.BaseDirectory,folder,name);
    try{if(File.Exists(path))return(File.ReadAllBytes(path),type);}catch(IOException){}catch(UnauthorizedAccessException){}
   }
   return null;
  });
 }
 void ReadPopupFit(string request)
 {
  var fit=PopupFit;
  if(fit==null)return;
  var prefix="GET /popup-fit/"+fit.Id+"/";
  if(!request.StartsWith(prefix,StringComparison.Ordinal))return;
  int end=request.IndexOf(' ',prefix.Length);
  if(end<0)return;
  var fields=request[prefix.Length..end].Split('/');
  if(fields.Length!=6)return;
  var sizes=new int[6];
  for(int i=0;i<sizes.Length;i++)
   if(!int.TryParse(fields[i],out sizes[i])||sizes[i]<0||sizes[i]>16384)return;
  if(sizes[0]==0||sizes[1]==0||sizes[4]==0||sizes[5]==0||sizes[2]>=sizes[0]||sizes[3]>=sizes[1])return;
  fit.Ready.TrySetResult(new(sizes[0],sizes[1],sizes[2],sizes[3],sizes[4],sizes[5]));
 }
 public void Dispose(){listener.Stop();CloseOuter();}
}




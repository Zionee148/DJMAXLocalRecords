using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace LadderRecords;
// 밴 판독기(app\BanReader.cs)를 녹화 영상에 돌리는 개발 도구. 제품에는 들어가지 않는다.
//   probe <계획.tsv> <결과.tsv> [fps] [동시 수]   구간의 장마다 다섯 칸의 띠에서 잰 숫자와 재킷 대조의 숫자를 그대로 적는다(문턱을 정할 때)
//   run   <계획.tsv> <결과 앞이름> [fps] [동시 수] [strips]   구간마다 프레임을 읽고, 정한 간격마다 키를 눌렀다고 보고 요청을 흉내 낸다(strips: 곡 없이 띠만으로 칸을 정한다)
//   scan  <영상> <처음 초> <끝 초> <fps> <결과.tsv>   구간 전체에서 무엇이든 읽힌 장만 적는다(대상 화면 밖의 훑기)
//   frames <결과.tsv> [strips]   표준 입력으로 받은 장(BGRA 1920×1080 을 이어 붙인 것)마다 다섯 칸에서 읽은 것과 재킷 대조의 숫자를 적는다(합성 시험. tools\ban_synth.py)
//   replay <읽힌 장.tsv> <누름.tsv> <결과.tsv>   훑기에서 읽힌 장(ban_test.py sweep)에 누름을 흉내 낸다: 대상 화면 밖에서 눌렀을 때 열리는가(ban_test.py off)
// 환경 변수 BAN_VIA=1600x900 을 주면 장마다 그 크기로 줄였다가 앱처럼 1920×1080 으로 키워 읽는다(다른 크기의 게임 화면 흉내. tools 의 --via)
// 재킷 본과 곡 목록은 제품의 것(app\runtime\data)을 빌드가 실행 파일 옆 data\ 로 복사해 쓴다.
// 쓰는 법과 계획 파일은 tools\ban_test.py 가 만든다.
static class Program
{
 const int W=BanScreen.Width,H=BanScreen.Height,Size=W*H*4;
 static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
 static double Num(string s)=>double.Parse(s,Inv);
 static string F(double v)=>v.ToString("0.###",Inv);
 static BanJackets? Jackets;static Func<int,int,string,bool>? Charts;
 static void LoadData()
 {
  Jackets=BanJackets.Load();
  using var doc=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"data","catalog.json")));var set=new HashSet<(int,int,string)>();
  foreach(var song in doc.RootElement.GetProperty("Songs").EnumerateArray())
   foreach(var chart in song.GetProperty("Charts").EnumerateArray())
    set.Add((song.GetProperty("SourceId").GetInt32(),chart.GetProperty("Button").GetInt32(),chart.GetProperty("Pattern").GetString()!));
  Charts=(s,b,p)=>set.Contains((s,b,p));
 }
 static string Match(byte[] frame,int s,BanStrip m){bool dim=BanScreen.Dim(m);if(Jackets==null)return $"{(dim?1:0)}\t-\t-\t-";var r=Jackets.Match(frame,BanScreen.Left[s],dim);return $"{(dim?1:0)}\t{r.Best}\t{r.Distance.ToString("0.####",Inv)}\t{r.Gap.ToString("0.####",Inv)}";}

 // ── 다른 크기의 게임 화면 흉내 ──
 // 1920×1080 장을 그 크기로 줄인다(게임이 그 크기로 직접 그린 화면 대신. 고품질 쌍삼차, 가장자리는 접어 비춘다). 그 장을 앱의 MainForm.Normalize 와
 // 같은 방법(GDI+ 기본 설정의 DrawImage)으로 1920×1080 으로 키우고, OfferBan 처럼 바이트를 옮긴다. 녹화를 한 번 더 뭉개는 셈이라 실제 게임보다 조금 거칠다
 static readonly System.Drawing.Size? Via=ParseVia(Environment.GetEnvironmentVariable("BAN_VIA"));
 static System.Drawing.Size? ParseVia(string? text){if(string.IsNullOrWhiteSpace(text))return null;var p=text.ToLowerInvariant().Split('x');return new(int.Parse(p[0],Inv),int.Parse(p[1],Inv));}
 static byte[] Scale(byte[] frame)
 {
  if(Via is not System.Drawing.Size via)return frame;
  for(int i=3;i<frame.Length;i+=4)frame[i]=255;   // 화면 복사는 불투명하다
  using var full=new Bitmap(W,H,PixelFormat.Format32bppArgb);Copy(frame,full,true);
  using var raw=new Bitmap(via.Width,via.Height);   // 앱의 CaptureFrame 이 만드는 것과 같은 형식
  using(var g=Graphics.FromImage(raw)){g.InterpolationMode=InterpolationMode.HighQualityBicubic;g.PixelOffsetMode=PixelOffsetMode.HighQuality;g.CompositingMode=CompositingMode.SourceCopy;using var wrap=new ImageAttributes();wrap.SetWrapMode(WrapMode.TileFlipXY);g.DrawImage(full,new Rectangle(0,0,via.Width,via.Height),0,0,W,H,GraphicsUnit.Pixel,wrap);}
  using var b=new Bitmap(1920,1080);using(var g=Graphics.FromImage(b))g.DrawImage(raw,0,0,1920,1080);   // MainForm.Normalize 그대로
  var scaled=new byte[Size];Copy(scaled,b,false);return scaled;
 }
 static void Copy(byte[] pixels,Bitmap bitmap,bool toBitmap)
 {
  var data=bitmap.LockBits(new Rectangle(0,0,W,H),toBitmap?ImageLockMode.WriteOnly:ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
  try{for(int y=0;y<H;y++)if(toBitmap)Marshal.Copy(pixels,y*W*4,data.Scan0+y*data.Stride,W*4);else Marshal.Copy(data.Scan0+y*data.Stride,pixels,y*W*4,W*4);}
  finally{bitmap.UnlockBits(data);}
 }

 static IEnumerable<byte[]> Frames(string video,double start,double seconds,double fps,int frames=0)
 {
  var info=new ProcessStartInfo("ffmpeg"){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
  foreach(var a in new[]{"-nostdin","-v","error","-ss",F(start)})info.ArgumentList.Add(a);
  if(seconds>0){info.ArgumentList.Add("-t");info.ArgumentList.Add(F(seconds));}
  foreach(var a in new[]{"-i",video,"-an"})info.ArgumentList.Add(a);
  if(frames>0){info.ArgumentList.Add("-frames:v");info.ArgumentList.Add(frames.ToString());}
  else{info.ArgumentList.Add("-vf");info.ArgumentList.Add("fps="+F(fps));}
  foreach(var a in new[]{"-f","rawvideo","-pix_fmt","bgra","-"})info.ArgumentList.Add(a);
  using var process=Process.Start(info)!;
  process.ErrorDataReceived+=(_,e)=>{if(!string.IsNullOrWhiteSpace(e.Data))Console.Error.WriteLine("ffmpeg: "+e.Data);};process.BeginErrorReadLine();
  var stream=process.StandardOutput.BaseStream;
  try
  {
   while(true)
   {
    var frame=new byte[Size];int got=0;
    while(got<Size){int n=stream.Read(frame,got,Size-got);if(n<=0)break;got+=n;}
    if(got<Size)yield break;
    yield return Scale(frame);
   }
  }
  finally{try{if(!process.HasExited)process.Kill();}catch{}}
 }
 static List<string[]> Lines(string path)=>File.ReadAllLines(path,Encoding.UTF8).Where(l=>l.Trim().Length>0&&!l.StartsWith('#')).Select(l=>l.Split('\t')).ToList();

 // ── 띠의 숫자 그대로 ──
 static int Probe(string planPath,string output,double fps,int workers)
 {
  var plans=Lines(planPath);var parts=new string[plans.Count];int done=0;var clock=Stopwatch.StartNew();
  Parallel.For(0,plans.Count,new ParallelOptions{MaxDegreeOfParallelism=workers},index=>
  {
   var plan=plans[index];double t0=Num(plan[2]),t1=Num(plan[3]);var sb=new StringBuilder();int k=0;
   foreach(var frame in Frames(plan[1],t0,t1-t0,fps))
   {
    double at=t0+k++/fps;
    for(int s=0;s<BanScreen.Slots;s++)
    {
     var m=BanScreen.Measure(frame,BanScreen.Left[s]);
     sb.Append($"{plan[0]}\t{F(at)}\t{s+1}\t{m.Button}\t{m.Hue:0.#}\t{m.Sat:0.###}\t{m.Val:0.###}\t{m.Flat:0.###}\t{m.TextHue:0.#}\t{m.TextSat:0.###}\t{m.TextVal:0.###}\t{m.Back:0.###}\t{m.First}\t{m.Last}\t{m.Count}\t{m.EdgeHue:0.#}\t{m.EdgeSat:0.###}\t{m.EdgeVal:0.###}\t{Match(frame,s,m)}\n");
    }
   }
   parts[index]=sb.ToString();
   int n=Interlocked.Increment(ref done);if(n%10==0||n==plans.Count)Console.WriteLine($"{n}/{plans.Count} ({clock.Elapsed.TotalSeconds:0}s)");
  });
  File.WriteAllText(output,"#id\tt\tslot\tbutton\thue\tsat\tval\tflat\ttext_hue\ttext_sat\ttext_val\tback\tfirst\tlast\tcount\tedge_hue\tedge_sat\tedge_val\tdim\tbest\tdistance\tgap\n"+string.Concat(parts),new UTF8Encoding(false));
  return 0;
 }
 // ── 구간 읽기와 요청 흉내 ──
 static string Show(BanCard c)=>$"{c.Button?.ToString()??"-"}|{c.Pattern??"-"}|{c.Song?.ToString()??"-"}";
 static bool Any(BanSight s)=>s.Cards.Any(c=>c.Button!=null||c.Pattern!=null||c.Song!=null);
 static string Row(BanSight s)=>string.Join("\t",s.Cards.Select(Show));
 static int Run(string planPath,string output,double fps,int workers,bool songs)
 {
  var plans=Lines(planPath);var sights=new string[plans.Count];var presses=new string[plans.Count];int done=0;var clock=Stopwatch.StartNew();
  Parallel.For(0,plans.Count,new ParallelOptions{MaxDegreeOfParallelism=workers},index=>
  {
   var plan=plans[index];string id=plan[0];double t0=Num(plan[2]),t1=Num(plan[3]),press0=Num(plan[4]),press1=Num(plan[5]),step=Num(plan[6]);
   var seen=new List<(double At,BanSight Sight)>();int k=0;
   foreach(var frame in Frames(plan[1],t0,t1-t0,fps))seen.Add((t0+k++/fps,BanScreen.Read(frame,Jackets,Charts)));
   var a=new StringBuilder();
   foreach(var (at,sight) in seen)if(Any(sight))a.Append($"{id}\t{F(at)}\t{Row(sight)}\n");
   a.Append($"{id}\t#frames\t{seen.Count}\n");
   var b=new StringBuilder();
   for(double press=press0;press<=press1+1e-9;press+=step)
   {
    // 누른 뒤의 장을 차례로 준다. 칸마다 보인 값과 그 시각을 적는다(값이 바뀌면 > 로 잇는다: 바뀌는 일은 없어야 한다)
    var watch=new BanWatch(press,songs);string open="-",end="-";var shown=new List<string>[BanScreen.Slots];for(int s=0;s<shown.Length;s++)shown[s]=new();var last=new BanCard?[BanScreen.Slots];
    foreach(var (at,sight) in seen)
    {
     if(at<press-1e-9)continue;
     var result=watch.Offer(at,sight);
     if(result==BanStep.Open)open=F(at);
     if(watch.Opened)for(int s=0;s<BanScreen.Slots;s++)if(watch.Cards[s] is BanCard card&&last[s]!=card){last[s]=card;shown[s].Add($"{Show(card)}@{F(at)}");}
     if(result==BanStep.Close){end="close@"+F(at);break;}
     if(result==BanStep.Fail){end="fail@"+F(at);break;}
    }
    b.Append($"{id}\t{F(press)}\t{open}\t{end}\t{string.Join("\t",shown.Select(l=>l.Count==0?"-":string.Join(">",l)))}\n");
   }
   sights[index]=a.ToString();presses[index]=b.ToString();
   int n=Interlocked.Increment(ref done);if(n%10==0||n==plans.Count)Console.WriteLine($"{n}/{plans.Count} ({clock.Elapsed.TotalSeconds:0}s)");
  });
  File.WriteAllText(output+".sights.tsv","#id\tt\ts1\ts2\ts3\ts4\ts5\n"+string.Concat(sights),new UTF8Encoding(false));
  File.WriteAllText(output+".presses.tsv","#id\tpress\topen\tend\ts1\ts2\ts3\ts4\ts5\n"+string.Concat(presses),new UTF8Encoding(false));
  return 0;
 }
 // 훑기: 구간 전체에서 무엇이든 읽힌 장만 적는다(대상 화면 밖에서 띠나 재킷이 읽히는가. ban_test.py sweep)
 static int Scan(string video,double t0,double t1,double fps,string output)
 {
  var sb=new StringBuilder("#t\ts1\ts2\ts3\ts4\ts5\n");int k=0;var clock=Stopwatch.StartNew();
  foreach(var frame in Frames(video,t0,t1-t0,fps))
  {
   double at=t0+k++/fps;var sight=BanScreen.Read(frame,Jackets,Charts);
   if(Any(sight))sb.Append($"{F(at)}\t{Row(sight)}\n");
   if(k%2000==0)Console.WriteLine($"{F(at)}s ({clock.Elapsed.TotalSeconds:0}s)");
  }
  sb.Append($"#frames\t{k}\n");File.WriteAllText(output,sb.ToString(),new UTF8Encoding(false));Console.WriteLine($"장 {k}, {clock.Elapsed.TotalSeconds:0}s");
  return 0;
 }
 // 훑기에서 무엇이든 읽힌 장만 가지고 누름을 흉내 낸다(읽힌 것이 없는 장은 주지 않아도 결과가 같다: 칸을 정하는 데는 읽힌 장만 쓰인다)
 static BanCard Parse(string text){var p=text.Split('|');return new(p[0]=="-"?null:int.Parse(p[0]),p[1]=="-"?null:p[1],p[2]=="-"?null:int.Parse(p[2]),"");}
 static int Replay(string sightsPath,string pressesPath,string output)
 {
  var seen=new Dictionary<string,List<(double At,BanSight Sight)>>();
  foreach(var p in Lines(sightsPath))
  {
   if(!seen.TryGetValue(p[0],out var list))seen[p[0]]=list=new();
   list.Add((Num(p[1]),new BanSight(p.Skip(3).Take(BanScreen.Slots).Select(Parse).ToArray())));
  }
  foreach(var list in seen.Values)list.Sort((a,b)=>a.At.CompareTo(b.At));
  var sb=new StringBuilder("#video\tpress\topen\tcards\n");int presses=0,opened=0;var empty=new BanSight(Enumerable.Repeat(new BanCard(null,null,null,""),BanScreen.Slots).ToArray());
  foreach(var p in Lines(pressesPath))
  {
   presses++;double press=Num(p[1]);var watch=new BanWatch(press);double? open=null;
   if(seen.TryGetValue(p[0],out var list))
   {
    int lo=0,hi=list.Count;while(lo<hi){int mid=(lo+hi)/2;if(list[mid].At<press-1e-9)lo=mid+1;else hi=mid;}
    for(int i=lo;i<list.Count&&list[i].At<=press+BanWatch.Wait+1e-9&&open==null;i++)if(watch.Offer(list[i].At,list[i].Sight)==BanStep.Open)open=list[i].At;
   }
   if(open==null)watch.Offer(press+BanWatch.Wait,empty);
   if(watch.Opened){opened++;sb.Append($"{p[0]}\t{F(press)}\t{F(open??press+BanWatch.Wait)}\t{string.Join(' ',watch.Cards.Select(c=>c is BanCard card?Show(card):"-"))}\n");}
  }
  sb.Append($"#presses\t{presses}\t{opened}\n");File.WriteAllText(output,sb.ToString(),new UTF8Encoding(false));Console.WriteLine($"누름 {presses}, 열림 {opened}");
  return 0;
 }
 // 합성한 장을 표준 입력으로 받는다
 static int Raw(string output)
 {
  using var input=Console.OpenStandardInput();var sb=new StringBuilder("#frame\tslot\tbutton\tpattern\tsong\tnote\tdim\tbest\tdistance\tgap\n");var frame=new byte[Size];int k=0;
  while(true)
  {
   int got=0;while(got<Size){int n=input.Read(frame,got,Size-got);if(n<=0)break;got+=n;}
   if(got<Size)break;
   var read=Scale(frame);var sight=BanScreen.Read(read,Jackets,Charts);
   for(int s=0;s<BanScreen.Slots;s++)
   {
    var c=sight.Cards[s];
    sb.Append($"{k}\t{s+1}\t{c.Button?.ToString()??"-"}\t{c.Pattern??"-"}\t{c.Song?.ToString()??"-"}\t{(c.Note==""?"-":c.Note)}\t{Match(read,s,BanScreen.Measure(read,BanScreen.Left[s]))}\n");
   }
   k++;
  }
  File.WriteAllText(output,sb.ToString(),new UTF8Encoding(false));Console.WriteLine($"장 {k}");
  return 0;
 }
 static int Main(string[] args)
 {
  Console.OutputEncoding=Encoding.UTF8;
  if(Via is System.Drawing.Size via)Console.Error.WriteLine($"화면: {via.Width}×{via.Height} 으로 줄였다가 1920×1080 으로 키워 읽는다");
  if(!(args.Length>0&&(args[^1]=="strips"||args[0]=="replay")))LoadData();
  if(args.Length>=3&&args[0]=="probe")return Probe(args[1],args[2],args.Length>3?Num(args[3]):10,args.Length>4?int.Parse(args[4]):4);
  if(args.Length>=3&&args[0]=="run")return Run(args[1],args[2],args.Length>3?Num(args[3]):10,args.Length>4?int.Parse(args[4]):4,!(args.Length>5&&args[5]=="strips"));
  if(args.Length>=6&&args[0]=="scan")return Scan(args[1],Num(args[2]),Num(args[3]),Num(args[4]),args[5]);
  if(args.Length>=4&&args[0]=="replay")return Replay(args[1],args[2],args[3]);
  if(args.Length>=2&&args[0]=="frames")return Raw(args[1]);       // 끝에 strips 를 붙이면 재킷 본 없이 띠만 읽는다
  Console.Error.WriteLine("probe <계획.tsv> <결과.tsv> [fps] [동시 수] | run <계획.tsv> <결과 앞이름> [fps] [동시 수] [strips] | scan <영상> <처음> <끝> <fps> <결과.tsv> | frames <결과.tsv> [strips] | replay <읽힌 장.tsv> <누름.tsv> <결과.tsv>");
  return 2;
 }
}

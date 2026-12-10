using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
namespace LadderRecords;
// 리절트 판독기(app\ResultReader.cs)를 녹화 영상에 돌리는 개발 도구. 제품에는 들어가지 않는다.
//   build <본.json> <표본.tsv>            표본(영상, 초, 자리, 수)의 글자를 모아 숫자 본을 만든다
//   run   <본.json> <계획.tsv> <결과 앞이름> [fps] [기한 초] [동시 수]   구간마다 프레임을 읽고, 0.5초마다 키를 눌렀다고 보고 요청을 흉내 낸다
//   scan  <본.json> <영상> <처음 초> <끝 초> <fps> <결과.tsv>   구간 전체에서 양쪽 칸을 읽어 표가 보였거나 수가 다 읽힌 장만 적는다(대상 화면 밖의 훑기. result_test.py sweep)
// 쓰는 법과 계획 파일은 tools\result_test.py 가 만든다.
static class Program
{
 const int W=ResultScreen.Width,H=ResultScreen.Height,Size=W*H*4;
 static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
 static double Num(string s)=>double.Parse(s,Inv);
 static string F(double v)=>v.ToString("0.###",Inv);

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
    yield return frame;
   }
  }
  finally{try{if(!process.HasExited)process.Kill();}catch{}}
 }
 static byte[] Grab(string video,double at)=>Frames(video,at,0,0,1).FirstOrDefault()??throw new InvalidOperationException($"프레임을 풀지 못했다: {video} {F(at)}");
 static List<string[]> Lines(string path)=>File.ReadAllLines(path,Encoding.UTF8).Where(l=>l.Trim().Length>0&&!l.StartsWith('#')).Select(l=>l.Split('\t')).ToList();

 static NumberSpot Spot(string name)
 {
  var part=name.Split(':');
  ResultSide Side(string s)=>s=="R"?ResultSide.Right:ResultSide.Left;
  return part[0] switch
  {
   "fs"=>ResultScreen.Freestyle,
   "2L"=>ResultScreen.Card(ResultSide.Left,false),"2R"=>ResultScreen.Card(ResultSide.Right,false),
   "3L"=>ResultScreen.Card(ResultSide.Left,true),"3R"=>ResultScreen.Card(ResultSide.Right,true),
   "round"=>ResultScreen.Cell(ResultKind.Round,int.Parse(part[1]),Side(part[2])),
   "final"=>ResultScreen.Cell(ResultKind.Final,int.Parse(part[1]),Side(part[2])),
   _=>throw new ArgumentException("모르는 자리: "+name)
  };
 }

 // ── 본 만들기 ──
 static int Build(string output,string samples)
 {
  var shapes=new Dictionary<(string Font,int Digit),List<(float[] Shape,double Aspect,string From)>>();int bad=0,taken=0;
  foreach(var group in Lines(samples).GroupBy(l=>(l[0],l[1])))
  {
   var frame=Grab(group.Key.Item1,Num(group.Key.Item2));
   foreach(var line in group)
   {
    var spot=Spot(line[2]);var (digits,_)=ResultScreen.Glyphs(frame,spot);string text=line[3];
    if(digits.Count!=text.Length){bad++;Console.WriteLine($"못 가름\t{Path.GetFileName(line[0])}\t{line[1]}\t{line[2]}\t{text}\t글자 {digits.Count}");continue;}
    for(int i=0;i<text.Length;i++)
    {
     var key=(spot.Font,text[i]-'0');if(!shapes.TryGetValue(key,out var list))shapes[key]=list=new();
     list.Add((ResultScreen.Shape(frame,digits[i]),digits[i].W/(double)digits[i].H,$"{Path.GetFileName(line[0])}@{line[1]}:{line[2]}"));taken++;
    }
   }
  }
  var fonts=shapes.Keys.Select(k=>k.Font).Distinct().OrderBy(f=>f).ToList();
  var mean=new Dictionary<(string,int),(float[] Shape,double Aspect)>();
  foreach(var (key,list) in shapes)
  {
   var sum=new double[ResultDigits.Wide*ResultDigits.High];foreach(var s in list)for(int i=0;i<sum.Length;i++)sum[i]+=s.Shape[i];
   double m=sum.Average(),norm=Math.Sqrt(sum.Sum(v=>(v-m)*(v-m)));
   mean[key]=(sum.Select(v=>(float)((v-m)/norm)).ToArray(),list.Average(s=>s.Aspect));
  }
  // 어떤 크기에 한 번도 안 나온 숫자는 다른 크기의 본을 빌린다(같은 글꼴을 줄인 것이다). 빌린 것은 적어 둔다.
  foreach(var font in fonts)for(int d=0;d<10;d++)
  {
   if(mean.ContainsKey((font,d)))continue;
   var other=fonts.Where(f=>mean.ContainsKey((f,d))&&shapes.ContainsKey((f,d))).OrderByDescending(f=>shapes[(f,d)].Count).FirstOrDefault()??throw new InvalidOperationException($"숫자 {d} 의 표본이 어디에도 없다");
   mean[(font,d)]=mean[(other,d)];Console.WriteLine($"빌림\t{font}\t{d}\t← {other}");
  }
  var sb=new StringBuilder("{\n");
  for(int f=0;f<fonts.Count;f++)
  {
   sb.Append($" \"{fonts[f]}\":{{\n");
   for(int d=0;d<10;d++)
   {
    var (shape,aspect)=mean[(fonts[f],d)];
    sb.Append($"  \"{d}\":{{\"aspect\":{aspect.ToString("0.####",Inv)},\"shape\":[{string.Join(",",shape.Select(v=>v.ToString("0.#####",Inv)))}]}}{(d<9?",":"")}\n");
   }
   sb.Append(f<fonts.Count-1?" },\n":" }\n");
  }
  sb.Append("}\n");File.WriteAllText(output,sb.ToString(),new UTF8Encoding(false));
  // 만든 본으로 모은 글자를 다시 읽어 가장 나쁜 점수와 차이를 본다(본을 만든 자료 그대로라 검증이 아니라 점검이다)
  var bank=new ResultDigits(File.ReadAllText(output));
  Console.WriteLine($"표본 글자 {taken}, 못 가른 줄 {bad}");
  foreach(var font in fonts)
  {
   double score=9,margin=9;int wrong=0,count=0;string worst="";
   for(int d=0;d<10;d++)if(shapes.TryGetValue((font,d),out var list))foreach(var s in list)
   {
    var m=bank.Match(font,s.Shape,s.Aspect);count++;if(m.Digit!=d){wrong++;Console.WriteLine($"다르게 읽힘\t{font}\t{d}→{m.Digit}\t{s.From}");}
    if(m.Score<score)score=m.Score;if(m.Margin<margin){margin=m.Margin;worst=$"{d} {s.From}";}
   }
   Console.WriteLine($"{font}\t글자 {count}\t숫자별 {string.Join(" ",Enumerable.Range(0,10).Select(d=>shapes.TryGetValue((font,d),out var l)?l.Count:0))}\t가장 낮은 점수 {score:0.000}\t가장 작은 차이 {margin:0.000} ({worst})\t다르게 읽힘 {wrong}");
  }
  return bad;
 }

 // ── 구간 읽기와 요청 흉내 ──
 sealed record Plan(string Id,string Video,double T0,double T1,ResultSide Side,double Press0,double Press1,double Step,string Paste);
 static void Paste(byte[] frame,byte[] patch,int w,int h,int x,int y){for(int r=0;r<h;r++)Buffer.BlockCopy(patch,r*w*4,frame,((y+r)*W+x)*4,w*4);}
 static int Run(string digits,string planPath,string output,double fps,double wait,int workers)
 {
  var bank=new ResultDigits(File.ReadAllText(digits));
  var plans=Lines(planPath).Select(l=>new Plan(l[0],l[1],Num(l[2]),Num(l[3]),l[4]=="R"?ResultSide.Right:ResultSide.Left,Num(l[5]),Num(l[6]),Num(l[7]),l.Length>8?l[8]:"")).ToList();
  var sights=new string[plans.Count];var presses=new string[plans.Count];int done=0;var clock=Stopwatch.StartNew();
  Parallel.For(0,plans.Count,new ParallelOptions{MaxDegreeOfParallelism=workers},index=>
  {
   var plan=plans[index];byte[]? patch=null;int pw=0,ph=0,px=0,py=0;
   if(plan.Paste!="")
   {
    // 합성: 다른 장면의 한 조각(영상;초;x;y;w;h)을 이 구간의 모든 장의 (dx,dy) 에 덮는다. 프리매치 2인의 상대 칸에 점수를 그려 넣는 데 쓴다.
    var part=plan.Paste.Split(';');var source=Grab(part[0],Num(part[1]));int sx=int.Parse(part[2]),sy=int.Parse(part[3]);
    pw=int.Parse(part[4]);ph=int.Parse(part[5]);px=int.Parse(part[6]);py=int.Parse(part[7]);patch=new byte[pw*ph*4];
    for(int r=0;r<ph;r++)Buffer.BlockCopy(source,((sy+r)*W+sx)*4,patch,r*pw*4,pw*4);
   }
   var seen=new List<(double At,ResultSight Sight)>();int k=0;
   foreach(var frame in Frames(plan.Video,plan.T0,plan.T1-plan.T0,fps))
   {
    if(patch!=null)Paste(frame,patch,pw,ph,px,py);
    seen.Add((plan.T0+k++/fps,ResultScreen.Read(frame,plan.Side,bank)));
   }
   var a=new StringBuilder();
   foreach(var (at,sight) in seen)if(sight.Kind!=ResultKind.None||sight.Note!="")a.Append($"{plan.Id}\t{F(at)}\t{sight.Kind}\t{sight.Value?.ToString()??"-"}\t{sight.Note}\n");
   a.Append($"{plan.Id}\t#frames\t{seen.Count}\t-\t-\n");
   var b=new StringBuilder();
   for(double press=plan.Press0;press<=plan.Press1+1e-9;press+=plan.Step)
   {
    var watch=new ResultWatch();(int Value,ResultKind Kind)? answer=null;double when=0;
    foreach(var (at,sight) in seen)
    {
     if(at<press-1e-9)continue;if(at>press+wait)break;
     answer=watch.Offer(at,sight);if(answer!=null){when=at;break;}
    }
    b.Append(answer is var (value,kind)?$"{plan.Id}\t{F(press)}\t{value}\t{F(when)}\t{kind}\n":$"{plan.Id}\t{F(press)}\t-\t-\t-\n");
   }
   sights[index]=a.ToString();presses[index]=b.ToString();
   int n=Interlocked.Increment(ref done);if(n%20==0||n==plans.Count)Console.WriteLine($"{n}/{plans.Count} ({clock.Elapsed.TotalSeconds:0}s)");
  });
  File.WriteAllText(output+".sights.tsv","#id\tt\tkind\tvalue\tnote\n"+string.Concat(sights),new UTF8Encoding(false));
  File.WriteAllText(output+".presses.tsv","#id\tpress\tvalue\tat\tkind\n"+string.Concat(presses),new UTF8Encoding(false));
  return 0;
 }
 // 훑기에서 적을 장: 표가 보였거나, 수가 다 읽혔다(SCORE 꼬리표가 없어 버린 것 tag, 두 자리에서 읽혀 버린 것 two 도 적는다). 플레이 화면은 거의 모든 장이 none 이라 적지 않는다
 static bool Worth(ResultSight s)=>s.Kind!=ResultKind.None||s.Note is "tag" or "two";
 static int Scan(string digits,string video,double t0,double t1,double fps,string output)
 {
  var bank=new ResultDigits(File.ReadAllText(digits));var sb=new StringBuilder("#t\tleft_kind\tleft_value\tleft_note\tright_kind\tright_value\tright_note\n");int k=0;var clock=Stopwatch.StartNew();
  foreach(var frame in Frames(video,t0,t1-t0,fps))
  {
   double at=t0+k++/fps;var l=ResultScreen.Read(frame,ResultSide.Left,bank);var r=ResultScreen.Read(frame,ResultSide.Right,bank);
   if(Worth(l)||Worth(r))sb.Append($"{F(at)}\t{l.Kind}\t{l.Value?.ToString()??"-"}\t{l.Note}\t{r.Kind}\t{r.Value?.ToString()??"-"}\t{r.Note}\n");
   if(k%2000==0)Console.WriteLine($"{F(at)}s ({clock.Elapsed.TotalSeconds:0}s)");
  }
  sb.Append($"#frames\t{k}\n");File.WriteAllText(output,sb.ToString(),new UTF8Encoding(false));Console.WriteLine($"장 {k}, {clock.Elapsed.TotalSeconds:0}s");
  return 0;
 }
 static int Main(string[] args)
 {
  Console.OutputEncoding=Encoding.UTF8;
  if(args.Length>=3&&args[0]=="build")return Build(args[1],args[2]);
  if(args.Length>=4&&args[0]=="run")return Run(args[1],args[2],args[3],args.Length>4?Num(args[4]):10,args.Length>5?Num(args[5]):8,args.Length>6?int.Parse(args[6]):4);
  if(args.Length>=7&&args[0]=="scan")return Scan(args[1],args[2],Num(args[3]),Num(args[4]),Num(args[5]),args[6]);
  Console.Error.WriteLine("build <본.json> <표본.tsv> | run <본.json> <계획.tsv> <결과 앞이름> [fps] [기한] [동시 수] | scan <본.json> <영상> <처음> <끝> <fps> <결과.tsv>");
  return 2;
 }
}

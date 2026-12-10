using System.Text.Json;
namespace LadderRecords;
// 리절트 등록(v1.3.0): 결과창(프리스타일·프리매치)과 래더·버서스의 점수표(라운드 표, 최종 RESULT)에서 본인 최종 SCORE 를 읽는다.
// 좌표는 1920×1080 기준이다. 자리와 문턱은 시험 영상에서 쟀다. 이 파일은 화면 그리기(WinForms)에 기대지 않는다:
// 영상 시험 도구(dotnet\ResultCheck)가 같은 파일을 그대로 쓴다.

/// <summary>본인 칸의 쪽. 기어 LEFT·CENTER 는 왼쪽, RIGHT 는 오른쪽이다(프리스타일의 결과창은 쪽이 없다).</summary>
enum ResultSide{Left,Right}
enum ResultKind{None,Freestyle,Match,Round,Final}
/// <summary>화면 한 장에서 본 것. Value 는 그 장에서 최종값의 자리에 읽힌 수다(결과창에서는 올라가는 중간값일 수 있어, 여러 장이 같아야 최종값으로 본다).</summary>
readonly record struct ResultSight(ResultKind Kind,int? Value,string Note);

/// <summary>숫자 글자의 본. 화면 종류(글자 크기)마다 0~9 의 평균 모양 하나씩.</summary>
sealed class ResultDigits
{
 public const int Wide=16,High=24;
 public sealed record Glyph(double Aspect,float[] Shape);
 readonly Dictionary<string,Glyph[]> fonts=new();
 public ResultDigits(string json)
 {
  using var doc=JsonDocument.Parse(json);
  foreach(var font in doc.RootElement.EnumerateObject())
  {
   var list=new Glyph[10];
   foreach(var digit in font.Value.EnumerateObject())
    list[int.Parse(digit.Name)]=new(digit.Value.GetProperty("aspect").GetDouble(),digit.Value.GetProperty("shape").EnumerateArray().Select(v=>v.GetSingle()).ToArray());
   if(list.Any(g=>g==null||g.Shape.Length!=Wide*High))throw new InvalidDataException("리절트 숫자의 본이 온전하지 않습니다.");
   fonts[font.Name]=list;
  }
 }
 public static ResultDigits Load()=>new(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"data","result-digits.json")));
 /// <summary>가장 닮은 숫자, 그 점수, 둘째와의 차이. 가로세로 비가 크게 다른 본은 견주지 않는다.</summary>
 public (int Digit,double Score,double Margin) Match(string font,float[] shape,double aspect)
 {
  int best=-1;double first=-1,second=-1;var list=fonts[font];
  for(int d=0;d<10;d++)
  {
   if(Math.Abs(list[d].Aspect-aspect)>.12)continue;
   double dot=0;var t=list[d].Shape;for(int i=0;i<t.Length;i++)dot+=t[i]*shape[i];
   if(dot>first){second=first;first=dot;best=d;}else if(dot>second)second=dot;
  }
  return(best,first,first-second);
 }
}

/// <summary>숫자 한 줄의 자리. Align: 0 은 가운데 맞춤(Anchor 가 줄의 가운데), -1 은 왼쪽 맞춤(첫 글자의 가운데), 1 은 오른쪽 맞춤(끝 글자의 가운데).</summary>
readonly record struct NumberSpot(string Font,int X0,int Y0,int X1,int Y1,int Top,int High,double Pitch,int Align,double Anchor,double Tail);
readonly record struct NumberRead(int? Value,string Note,int Count,double First,double Score,double Margin);

static class ResultScreen
{
 public const int Width=1920,Height=1080,Bright=200;
 public const double MinScore=.80,MinMargin=.08;
 public readonly record struct Box(int X0,int Y0,int X1,int Y1,int Area){public int W=>X1-X0;public int H=>Y1-Y0;}

 public static int Lum(byte[] p,int x,int y){int i=(y*Width+x)*4;return(114*p[i]+587*p[i+1]+299*p[i+2])/1000;}
 static (double R,double G,double B) Mean(byte[] p,int x0,int y0,int x1,int y1)
 {
  long r=0,g=0,b=0;for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++){int i=(y*Width+x)*4;b+=p[i];g+=p[i+1];r+=p[i+2];}
  double n=(x1-x0)*(y1-y0);return(r/n,g/n,b/n);
 }
 /// <summary>밝은 화소가 이어진 덩이(여덟 방향)의 상자. 왼쪽부터.</summary>
 public static List<Box> Blobs(byte[] p,int x0,int y0,int x1,int y1,int minArea)
 {
  int w=x1-x0,h=y1-y0;var mark=new bool[w*h];var found=new List<Box>();var stack=new Stack<int>();
  for(int y=0;y<h;y++)for(int x=0;x<w;x++)mark[y*w+x]=Lum(p,x0+x,y0+y)>Bright;
  for(int start=0;start<mark.Length;start++)
  {
   if(!mark[start])continue;
   int ax=w,ay=h,bx=-1,by=-1,area=0;mark[start]=false;stack.Push(start);
   while(stack.Count>0)
   {
    int at=stack.Pop(),cx=at%w,cy=at/w;area++;
    if(cx<ax)ax=cx;if(cx>bx)bx=cx;if(cy<ay)ay=cy;if(cy>by)by=cy;
    for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
    {
     int nx=cx+dx,ny=cy+dy;if(nx<0||ny<0||nx>=w||ny>=h)continue;
     int n=ny*w+nx;if(mark[n]){mark[n]=false;stack.Push(n);}
    }
   }
   if(area>=minArea)found.Add(new(x0+ax,y0+ay,x0+bx+1,y0+by+1,area));
  }
  found.Sort((a,b)=>a.X0!=b.X0?a.X0.CompareTo(b.X0):a.Y0.CompareTo(b.Y0));
  return found;
 }
 /// <summary>글자 상자의 밝기를 16×24 로 줄여(넓이 평균) 평균을 빼고 길이를 1 로 맞춘 모양.</summary>
 public static float[] Shape(byte[] p,Box b)
 {
  int w=b.W,h=b.H;var mid=new double[ResultDigits.Wide*h];
  for(int i=0;i<ResultDigits.Wide;i++)
  {
   double from=i*(double)w/ResultDigits.Wide,to=(i+1)*(double)w/ResultDigits.Wide;
   for(int y=0;y<h;y++)
   {
    double sum=0;
    for(int x=(int)from;x<w&&x<to;x++){double cover=Math.Min(to,x+1)-Math.Max(from,x);if(cover>0)sum+=cover*Lum(p,b.X0+x,b.Y0+y);}
    mid[y*ResultDigits.Wide+i]=sum/(to-from);
   }
  }
  var shape=new float[ResultDigits.Wide*ResultDigits.High];double mean=0;
  for(int j=0;j<ResultDigits.High;j++)
  {
   double from=j*(double)h/ResultDigits.High,to=(j+1)*(double)h/ResultDigits.High;
   for(int i=0;i<ResultDigits.Wide;i++)
   {
    double sum=0;
    for(int y=(int)from;y<h&&y<to;y++){double cover=Math.Min(to,y+1)-Math.Max(from,y);if(cover>0)sum+=cover*mid[y*ResultDigits.Wide+i];}
    double v=sum/(to-from);shape[j*ResultDigits.Wide+i]=(float)v;mean+=v;
   }
  }
  mean/=shape.Length;double norm=0;
  for(int i=0;i<shape.Length;i++){shape[i]-=(float)mean;norm+=shape[i]*shape[i];}
  norm=Math.Sqrt(norm);if(norm>0)for(int i=0;i<shape.Length;i++)shape[i]/=(float)norm;
  return shape;
 }
 /// <summary>숫자 자리의 덩이를 글자와 그 밖의 것으로 가른다. 글자는 높이·윗자리·너비가 그 자리의 글자 크기와 맞는 덩이다.</summary>
 public static (List<Box> Digits,List<Box> Others) Glyphs(byte[] p,NumberSpot s)
 {
  var digits=new List<Box>();var others=new List<Box>();
  foreach(var b in Blobs(p,s.X0,s.Y0,s.X1,s.Y1,1))
  {
   bool digit=Math.Abs(b.H-s.High)<=Math.Max(3,s.High*.07)&&Math.Abs(b.Y0-s.Top)<=Math.Max(3,s.High*.06)&&b.W<=s.Pitch*1.05&&b.W>=s.Pitch*.25;
   (digit?digits:others).Add(b);
  }
  return(digits,others);
 }
 /// <summary>
 /// 자리 하나의 수를 읽는다. 글자가 6개(7개는 1000000 뿐)이고, 글자마다 정해진 칸의 가운데에 있고, 모두 본과 닮았을 때만 값을 낸다.
 /// 글자 줄에 글자가 아닌 밝은 덩이가 걸쳐 있으면(커서, 팝업, 번지는 연출) 내지 않는다.
 /// </summary>
 public static NumberRead Number(byte[] p,NumberSpot s,ResultDigits bank)
 {
  var (digits,others)=Glyphs(p,s);
  if(digits.Count==0)return new(null,others.Count==0?"empty":"none",0,0,0,0);
  double lo=digits[0].X0-s.Pitch*.6,hi=digits[^1].X1+s.Pitch*s.Tail;
  foreach(var o in others)if(o.Area>=12&&o.X1>lo&&o.X0<hi&&o.Y1>s.Top+2&&o.Y0<s.Top+s.High-2)return new(null,"dirty",digits.Count,0,0,0);
  int n=digits.Count;if(n!=6&&n!=7)return new(null,"count"+n,n,0,0,0);
  double first=s.Align==0?s.Anchor-(n-1)*s.Pitch/2:s.Align<0?s.Anchor:s.Anchor-(n-1)*s.Pitch,tolerance=Math.Max(3,s.Pitch*.14);
  for(int i=0;i<n;i++)if(Math.Abs((digits[i].X0+digits[i].X1)/2d-(first+i*s.Pitch))>tolerance)return new(null,"grid",n,first,0,0);
  int value=0;double score=9,margin=9;
  foreach(var d in digits)
  {
   var m=bank.Match(s.Font,Shape(p,d),d.W/(double)d.H);
   if(m.Score<score)score=m.Score;if(m.Margin<margin)margin=m.Margin;
   if(m.Digit<0||m.Score<MinScore||m.Margin<MinMargin)return new(null,"weak",n,first,score,margin);
   value=value*10+m.Digit;
  }
  if(n==7&&value!=1000000)return new(null,"seven",n,first,score,margin);
  return new(value,"ok",n,first,score,margin);
 }

 // ── 결과창(프리스타일·프리매치) ──
 public static NumberSpot Freestyle=>new("fs",730,706,1190,806,719,75,58,0,960,.6);
 /// <summary>프리매치의 본인 카드. 2인은 화면의 양 끝 쪽 카드 둘, 3인 이상은 더 바깥의 큰 카드다.</summary>
 public static NumberSpot Card(ResultSide side,bool many)
 {
  int cx=side==ResultSide.Left?(many?370:470):(many?1551:1451);
  return new("fm",cx-176,746,cx+178,828,758,58,45,0,cx+1.5,.3);
 }
 static readonly double[] TagLetters={0,11,24,40.5,53.5};
 /// <summary>숫자의 왼쪽 위에 붙는 SCORE 꼬리표의 글자 다섯이 제자리에 있는가. 결과창의 SCORE 자리임을 확인하는 닻이다.</summary>
 public static bool Tag(byte[] p,NumberSpot s,NumberRead read)
 {
  bool fs=s.Font=="fs";int top=s.Top-(fs?31:30);
  double want=read.First-(fs?20:read.Count==7?18:15.5);
  var letters=Blobs(p,(int)read.First-34,top-6,(int)read.First+64,top+22,8).Where(b=>b.H>=13&&b.H<=17&&Math.Abs(b.Y0-top)<=2).ToList();
  if(letters.Count!=5||Math.Abs(letters[0].X0-want)>6)return false;
  for(int i=1;i<5;i++)if(Math.Abs(letters[i].X0-letters[0].X0-TagLetters[i])>3)return false;
  return true;
 }
 static ResultSight Card(byte[] p,ResultSide side,ResultDigits bank)
 {
  ResultSight? found=null;string note="";
  foreach(var (kind,spot) in new[]{(ResultKind.Freestyle,Freestyle),(ResultKind.Match,Card(side,false)),(ResultKind.Match,Card(side,true))})
  {
   var read=Number(p,spot,bank);
   if(read.Value is not int value){if(read.Note!="empty"&&note=="")note=read.Note;continue;}
   if(!Tag(p,spot,read)){note="tag";continue;}   // 수는 다 읽혔는데 SCORE 꼬리표가 없다: 다른 자리의 사유보다 이것을 적는다(영상 시험이 이런 장을 센다)
   if(found!=null)return new(ResultKind.None,null,"two");
   found=new(kind,value,"ok");
  }
  return found??new(ResultKind.None,null,note);
 }

 // ── 래더·버서스의 점수표 ──
 // 줄마다 위에 빨간 ROUND 띠와 흰 곡명 띠가 있고, 가운데 재킷의 양옆에 두 사람의 SCORE 가 있다. 라운드 표는 줄 간격 300, 최종 RESULT 는 280 이고 70 만큼 아래다.
 enum RowKind{Empty,Dash,Number,Bad}
 // 띠는 빨간 줄 28(위에서 0~27)과 흰 줄 28(28~55)이다. 곡명은 흰 띠의 가운데에 있어 맨 위 넷과 맨 아래 다섯 줄에는 글자가 없다
 static int BandTop(ResultKind kind,int row)=>kind==ResultKind.Round?126+300*row:196+280*row;
 static int DigitTop(ResultKind kind,int row)=>kind==ResultKind.Round?244+300*row:314+280*row;
 static bool Band(byte[] p,int top)
 {
  var red=Mean(p,812,top+6,1108,top+24);if(!(red.R>170&&red.G<130&&red.B<130))return false;
  // 곡명이 길면 글자가 띠의 양 끝까지 온다. 글자가 없는 줄만 본다
  return White(p,top+29,812,1108)>=.9&&White(p,top+30,812,1108)>=.9&&White(p,top+53,812,1108)>=.9&&White(p,top+54,812,1108)>=.9;
 }
 public static ResultKind Table(byte[] p)=>Band(p,BandTop(ResultKind.Round,0))?ResultKind.Round:Band(p,BandTop(ResultKind.Final,0))?ResultKind.Final:ResultKind.None;
 public static NumberSpot Cell(ResultKind kind,int row,ResultSide side)
 {
  int top=DigitTop(kind,row);
  return side==ResultSide.Left?new("tab",660,top-12,872,top+44,top,32,25,1,846.2,.5):new("tab",1050,top-12,1262,top+44,top,32,25,-1,1075.5,.6);
 }
 /// <summary>점수 옆의 승패 막대: LOSE 는 빨강, WIN 은 청록, DRAW 는 주황.</summary>
 static bool Bar(byte[] p,int top,ResultSide side)
 {
  int x=side==ResultSide.Left?874:1040;var (r,g,b)=Mean(p,x,top-20,x+6,top+50);
  return r>180&&g<120&&b<120||r<120&&g>160&&b>160||r>200&&g>90&&g<170&&b<80;
 }
 static (RowKind Kind,int Value,string Note) Row(byte[] p,ResultKind kind,int row,ResultSide side,ResultDigits bank)
 {
  var spot=Cell(kind,row,side);var blobs=Blobs(p,spot.X0,spot.Y0,spot.X1,spot.Y1,6);
  if(blobs.Count==0)return(RowKind.Empty,0,"empty");
  if(blobs.Count==1)
  {
   var b=blobs[0];double cx=(b.X0+b.X1)/2d,cy=(b.Y0+b.Y1)/2d,want=side==ResultSide.Left?850.5:1070.5;
   if(b.W>=8&&b.W<=14&&b.H>=1&&b.H<=4&&Math.Abs(cx-want)<=3&&Math.Abs(cy-(spot.Top+19))<=3)return(RowKind.Dash,0,"dash");
  }
  var read=Number(p,spot,bank);
  if(read.Value is not int value)return(RowKind.Bad,0,read.Note);
  return Bar(p,spot.Top,side)?(RowKind.Number,value,"ok"):(RowKind.Bad,0,"bar");
 }
 static double White(byte[] p,int y,int x0,int x1)
 {
  int n=0;for(int x=x0;x<x1;x++){int i=(y*Width+x)*4;if(Math.Min(p[i],Math.Min(p[i+1],p[i+2]))>=170)n++;}
  return n/(double)(x1-x0);
 }
 /// <summary>
 /// 아직 치지 않은 다음 라운드의 줄인가: 큰 상자(`?` 나 다음 곡의 큰 재킷)의 흰 테두리가 위아래에 있다.
 /// 방금 친 라운드의 줄은 띠가 뜨기 전에도 재킷이 작아 이 테두리가 없다. 그래서 "빨간 띠가 있는 마지막 줄의 다음 줄이 큰 상자"면 그 마지막 줄이 방금 끝난 라운드다.
 /// </summary>
 public static bool NextBox(byte[] p,int bandTop)
 {
  if(bandTop+230>=Height)return false;
  double top=Math.Max(White(p,bandTop+42,874,1046),White(p,bandTop+43,874,1046)),bottom=Math.Max(White(p,bandTop+224,874,1046),White(p,bandTop+225,874,1046));
  return top>=.9&&bottom>=.9&&White(p,bandTop+38,874,1046)<.5&&White(p,bandTop+229,874,1046)<.5;
 }
 static ResultSight Table(byte[] p,ResultKind kind,ResultSide side,ResultDigits bank)
 {
  if(kind==ResultKind.Final)
  {
   // 줄은 위에서부터 차례로 뜬다. 셋째 줄에 수가 뜨면 그 수가, 줄표가 뜨면(2:0 으로 끝난 매치) 둘째 줄이 마지막 라운드다.
   // 줄표는 두 칸에 함께 뜬다. 한쪽이 커서에 가려도 다른 쪽에서 본다. 친 줄은 수보다 승패 막대가 먼저 뜨므로, 막대에 색이 있으면 줄표로 보지 않는다
   var third=Row(p,kind,2,side,bank);
   if(third.Kind==RowKind.Number)return new(kind,third.Value,"row3");
   var other=Row(p,kind,2,side==ResultSide.Left?ResultSide.Right:ResultSide.Left,bank);
   if(third.Kind!=RowKind.Dash&&other.Kind!=RowKind.Dash)return new(kind,null,"wait:"+third.Note);
   if(other.Kind==RowKind.Number||Bar(p,DigitTop(kind,2),side))return new(kind,null,"wait:dash");
   var second=Row(p,kind,1,side,bank);
   return second.Kind==RowKind.Number?new(kind,second.Value,"row2"):new(kind,null,"row2:"+second.Note);
  }
  int last=0;while(last<2&&Band(p,BandTop(kind,last+1)))last++;
  if(last==2)return new(kind,null,"bands3");
  var row=Row(p,kind,last,side,bank);
  if(row.Kind!=RowKind.Number)return new(kind,null,$"row{last+1}:{row.Note}");
  return NextBox(p,BandTop(kind,last+1))?new(kind,row.Value,$"row{last+1}"):new(kind,null,$"row{last+1}:next");
 }

 /// <summary>화면 한 장(BGRA, 1920×1080)에서 본인 최종 SCORE 의 자리를 읽는다.</summary>
 public static ResultSight Read(byte[] bgra,ResultSide side,ResultDigits bank)
 {
  if(bgra.Length!=Width*Height*4)throw new ArgumentException("화면의 크기가 1920×1080 이 아닙니다.");
  var kind=Table(bgra);
  return kind==ResultKind.None?Card(bgra,side,bank):Table(bgra,kind,side,bank);
 }
}

/// <summary>
/// 요청 하나가 화면을 이어 보며 최종값을 정한다. 같은 값이 Reads 장 넘게, 첫 장과 끝 장이 Span 초 넘게 벌어져 읽혀야 낸다:
/// 결과창의 SCORE 는 0 에서 올라가며 장마다 값이 달라, 같은 값이 이어지는 것은 최종값뿐이다.
/// 사이에 읽히지 않는 장(팝업, 번지는 연출)은 Gap 초까지 건너뛰어 잇고, 다른 값이 읽히면 처음부터 다시 센다.
/// 라운드 표가 값이 든 채로 갑자기 나타나면(바로 앞 Gap 초 동안 표가 보이지 않았다) 그 값은 Fresh 초 넘게 이어져야 낸다:
/// 2·3라운드 표는 앞 라운드의 표와 같은 모습으로 한 프레임(60분의 1초) 떴다가 새 줄이 채워진다. 그 프레임에서 게임이 잠깐 멈추면
/// 앞 라운드의 값이 같은 값으로 이어져 읽힌다. 처음 뜨는 표는 언제나 빈 줄을 먼저 보이고 값은 0.4초쯤 뒤에 나타나므로 이 조건에 걸리지 않는다.
/// 걸리는 것은 메뉴를 닫아 다시 뜬 표뿐이다. 요청의 첫 장은 갑자기 나타난 것으로 보지 않는다(표가 떠 있을 때 누른 보통의 경우다).
/// </summary>
sealed class ResultWatch
{
 public const int Reads=3;
 public const double Span=.18,Gap=1.0,Fresh=.5;
 int? value;ResultKind kind;int count;double first,last,need=Span;bool seen;double? tableAt;
 public (int Value,ResultKind Kind)? Offer(double at,ResultSight sight)
 {
  bool sudden=sight.Kind==ResultKind.Round&&sight.Value!=null&&seen&&!(tableAt is double shown&&at-shown<=Gap);
  seen=true;if(sight.Kind==ResultKind.Round)tableAt=at;
  if(sight.Value is not int v)return null;
  if(sudden||value!=v||kind!=sight.Kind||at-last>Gap){value=v;kind=sight.Kind;count=1;first=last=at;need=sudden?Fresh:Span;return null;}
  count++;last=at;
  return count>=Reads&&last-first>=need?(v,kind):null;
 }
}

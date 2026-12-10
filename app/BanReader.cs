namespace LadderRecords;
// 밴 점수표(v1.3.0): 래더·버서스의 밴 화면에서 후보 다섯의 곡·버튼·패턴을 읽는다.
// 좌표는 1920×1080 기준이다. 자리와 문턱은 시험 영상에서 쟀다. 이 파일은 화면 그리기(WinForms)에 기대지 않는다:
// 영상 시험 도구(dotnet\BanCheck)가 같은 파일을 그대로 쓴다.
//   - 곡은 재킷으로 정한다. 곡명 자리는 두 줄로 꺾이고 길면 잘리며, 방송 장식이나 커서에 가린다.
//   - 버튼은 재킷 아래 띠의 바탕색, 패턴은 띠 오른쪽 상자의 글자가 차지한 너비와 그 색으로 정한다. 둘 다 맞아야 낸다.
//   - 점수표는 재킷 사이의 틈에 뜬다. 판독은 재킷과 띠의 안쪽만 보므로 점수표가 떠 있어도 같은 값을 읽는다.

/// <summary>후보 한 칸에서 잰 띠의 숫자. 문턱을 정할 때 시험 도구가 그대로 적는다.</summary>
readonly record struct BanStrip(int Button,double Hue,double Sat,double Val,double Flat,double TextHue,double TextSat,double TextVal,double Back,int First,int Last,int Count,double EdgeHue,double EdgeSat,double EdgeVal);
/// <summary>후보 한 칸에서 읽은 것. 읽지 못한 것은 null 이다. Song 은 곡 번호(catalog 의 SourceId).</summary>
readonly record struct BanCard(int? Button,string? Pattern,int? Song,string Note)
{
 public bool Strip=>Button!=null&&Pattern!=null;
 public bool Whole=>Strip&&Song!=null;
}
/// <summary>화면 한 장에서 본 다섯 칸(왼쪽부터).</summary>
sealed record BanSight(BanCard[] Cards)
{
 public int Strips=>Cards.Count(c=>c.Strip);
}

static class BanScreen
{
 public const int Width=1920,Height=1080,Slots=5;
 /// <summary>재킷의 왼쪽 끝. 재킷은 180×180 이고 위가 410 이다.</summary>
 public static readonly int[] Left={230,550,870,1190,1510};
 public const int JacketTop=410,JacketSize=180;
 /// <summary>버튼과 그 띠의 색상(도). 개발용 화면에서 잰 가운데 값이다: 4B 150.3, 5B 195.8, 6B 33.9, 8B 239.4.</summary>
 public static readonly int[] Buttons={4,5,6,8};
 static readonly double[] BandHue={150,196,34,239};
 const double BandTurn=14,BandSat=.3,BandVal=.1;

 static (double H,double S,double V) Hsv(double r,double g,double b)
 {
  double mx=Math.Max(r,Math.Max(g,b)),mn=Math.Min(r,Math.Min(g,b)),d=mx-mn;
  double h=d<1e-6?0:mx==r?((g-b)/d%6+6)%6:mx==g?(b-r)/d+2:(r-g)/d+4;
  return(h*60,mx<1e-6?0:d/mx,mx/255);
 }
 static double Turn(double a,double b){double d=Math.Abs(a-b)%360;return d>180?360-d:d;}

 /// <summary>띠의 숫자를 잰다. x 는 그 칸 재킷의 왼쪽 끝.</summary>
 public static BanStrip Measure(byte[] p,int x)
 {
  // 바탕: 버튼 글자와 패턴 상자 사이의 글자 없는 자리. 밝기는 자리마다 조금 다르고(윤) 색상은 같다: 화소마다 어느 버튼의 색상인지 가리고,
  // 가장 많이 나온 버튼과 그 비율(Flat)을 낸다. 커서가 조금 걸쳐도 비율이 조금 내려갈 뿐이다
  const int bx0=44,bx1=87,by0=596,by1=617;int n=(bx1-bx0)*(by1-by0);
  var rs=new byte[n];var gs=new byte[n];var bs=new byte[n];var votes=new int[BandHue.Length];int k=0;
  for(int y=by0;y<by1;y++)for(int c=bx0;c<bx1;c++)
  {
   int i=(y*Width+x+c)*4;bs[k]=p[i];gs[k]=p[i+1];rs[k]=p[i+2];k++;
   var (ph,ps,pv)=Hsv(p[i+2],p[i+1],p[i]);if(ps<BandSat||pv<BandVal)continue;
   for(int b=0;b<BandHue.Length;b++)if(Turn(ph,BandHue[b])<=BandTurn){votes[b]++;break;}
  }
  int top=0;for(int b=1;b<votes.Length;b++)if(votes[b]>votes[top])top=b;
  var band=Hsv(Median(rs),Median(gs),Median(bs));
  // 상자: 바깥 테두리(x+90·91, x+168·169), 그 안의 어두운 테두리(x+92·93, x+166·167), 어두운 바탕(x+94…165)에 패턴 색의 글자.
  // 안쪽 테두리를 한 화소 비켜 잘라, 바탕(어두운 쪽 5분의 1 자리의 값)과 가장 밝은 쪽의 가운데를 넘는 화소를 글자로 본다(MAXIMUM 은 글자가 안쪽의 3분의 1 을 넘게 덮는다)
  const int tx0=95,tx1=166,ty0=599,ty1=613;int w=tx1-tx0,h=ty1-ty0;var val=new byte[w*h];
  for(int y=0;y<h;y++)for(int c=0;c<w;c++){int i=((ty0+y)*Width+x+tx0+c)*4;val[y*w+c]=Math.Max(p[i],Math.Max(p[i+1],p[i+2]));}
  var sorted=(byte[])val.Clone();Array.Sort(sorted);int back=sorted[sorted.Length/5],peak=sorted[sorted.Length*99/100];
  int first=-1,last=-1,count=0;double tr=0,tg=0,tb=0;
  if(peak-back>=40)
  {
   int cut=(back+peak)/2;
   for(int c=0;c<w;c++)
   {
    int col=0;
    for(int y=0;y<h;y++)if(val[y*w+c]>cut){int i=((ty0+y)*Width+x+tx0+c)*4;tb+=p[i];tg+=p[i+1];tr+=p[i+2];col++;}
    count+=col;if(col>=2){if(first<0)first=tx0+c;last=tx0+c;}
   }
  }
  var text=count>0?Hsv(tr/count,tg/count,tb/count):(0,0,0);
  // 상자의 왼쪽·오른쪽 바깥 테두리(패턴 색)
  double er=0,eg=0,eb=0;int en=0;
  for(int y=600;y<612;y++)foreach(int c in new[]{90,91,168,169}){int i=(y*Width+x+c)*4;eb+=p[i];eg+=p[i+1];er+=p[i+2];en++;}
  var edge=Hsv(er/en,eg/en,eb/en);
  return new(votes[top]>0?Buttons[top]:0,band.H,band.S,band.V,votes[top]/(double)n,text.Item1,text.Item2,text.Item3,back/255.0,first,last,count,edge.H,edge.S,edge.V);
 }
 static int Median(byte[] values){var s=(byte[])values.Clone();Array.Sort(s);return s[s.Length/2];}

 // 패턴: 글자의 처음·끝 열(재킷의 왼쪽 끝에서 잰다)과 글자 색상의 범위. 개발용 화면에서 잰 값은
 // NORMAL 101…159·41~49°, HARD 112…149·20~24°, MAXIMUM 96…163·340~342°, SC 123…137·312~332°(SC 는 띠의 색이 번져 넓다. MAXIMUM 과는 너비로 갈린다)
 static readonly (string Name,int First,int Last,double Hue,double Turn)[] Patterns={("NORMAL",101,159,47,11),("HARD",112,149,23,9),("MAXIMUM",96,163,341,11),("SC",123,137,322,22)};
 const int TextSlack=2;
 const double MinFlat=.8,TextSat=.4,TextRise=.12;

 /// <summary>잰 숫자로 버튼과 패턴을 정한다. 띠의 색상이 한 버튼으로 모이지 않거나 상자의 글자가 어느 패턴의 자리·색과도 맞지 않으면 그쪽을 비운다.</summary>
 public static BanCard Card(BanStrip m)
 {
  int? button=m.Button!=0&&m.Flat>=MinFlat?m.Button:null;string? pattern=null;
  if(m.First>=0&&m.TextSat>=TextSat&&m.TextVal-m.Back>=TextRise&&m.EdgeVal>m.Back)
   foreach(var k in Patterns)
    if(Math.Abs(m.First-k.First)<=TextSlack&&Math.Abs(m.Last-k.Last)<=TextSlack&&Turn(m.TextHue,k.Hue)<=k.Turn&&Turn(m.EdgeHue,k.Hue)<=k.Turn+6){pattern=k.Name;break;}
  return new(button,pattern,null,button==null?pattern==null?"band+box":"band":pattern==null?"box":"");
 }

 // 밴한 카드는 띠의 밝기가 절반이 된다. 버튼마다 또렷한 값(4B .47, 5B .59, 6B .61, 8B .62 위)과 흐려진 값(.28, .35, .37, .36 아래)의 사이
 static readonly double[] DimBelow={.37,.46,.49,.49};
 /// <summary>밴해서 흐려진 카드인가(재킷도 색은 그대로 절반으로 어두워지고 가운데에 X 가 덮인다).</summary>
 public static bool Dim(BanStrip m){int i=Array.IndexOf(Buttons,m.Button);return i>=0&&m.Val<DimBelow[i];}

 /// <summary>
 /// 화면 한 장(BGRA, 1920×1080)에서 다섯 칸을 읽는다. 재킷 본을 주면 띠가 읽힌 칸의 곡도 정한다.
 /// charts(곡 번호, 버튼, 패턴)를 주면 곡 목록에 그 곡의 그 버튼·패턴이 있어야 곡을 낸다.
 /// settled 에서 참인 칸(BanWatch 가 이미 정해 잠근 칸)은 띠만 읽고 재킷은 다시 견주지 않는다(띠는 닫을 때를 알려고 다섯 칸 모두 읽는다).
 /// </summary>
 public static BanSight Read(byte[] bgra,BanJackets? jackets=null,Func<int,int,string,bool>? charts=null,bool[]? settled=null)
 {
  if(bgra.Length!=Width*Height*4)throw new ArgumentException("화면의 크기가 1920×1080 이 아닙니다.");
  var cards=new BanCard[Slots];
  for(int s=0;s<Slots;s++)
  {
   var m=Measure(bgra,Left[s]);var card=Card(m);
   if(card.Strip&&jackets!=null&&settled?[s]!=true)
   {
    var match=jackets.Match(bgra,Left[s],Dim(m));
    if(match.Song is not int song)card=card with{Note="jacket"};
    else if(charts!=null&&!charts(song,card.Button!.Value,card.Pattern!))card=card with{Note="chart"};
    else card=card with{Song=song};
   }
   cards[s]=card;
  }
  return new(cards);
 }
}

/// <summary>재킷 대조의 결과. Song 은 낼 수 있을 때만 있다. Best 는 가장 닮은 곡, Distance 는 그 곡과의 거리(0 이면 같다), Gap 은 둘째로 닮은 곡과 벌어진 만큼.</summary>
readonly record struct BanMatch(int? Song,int Best,double Distance,double Gap);

/// <summary>
/// 재킷 본(app\runtime\data\ban-jackets.bin). 곡마다 재킷을 20×20 칸으로 나눈 칸의 평균색에서 평균을 빼고 길이를 1 로 맞춘 값이다(그림은 싣지 않는다).
/// 화면의 재킷 자리도 같은 값으로 만들어 내적으로 견준다: 밝기가 고르게 바뀌어도 값이 같다.
/// 또렷한 카드는 칸 전체로 견준다. 밴한 카드(절반으로 어두워지고 가운데에 X 가 덮인다)는 가운데를 뺀 칸으로, 채널마다 평균을 빼서 견준다
/// (가운데를 빼면 바탕색이 고른 재킷끼리 닮게 나오는데, 채널마다 평균을 빼면 바탕색이 아니라 무늬로 갈린다).
/// 가장 닮은 곡이 충분히 닮았고 둘째와 충분히 벌어져야 낸다. 본은 tools\ban_jackets.py features 가 곡 목록의 곡마다 만든다.
/// </summary>
sealed class BanJackets
{
 public const int Grid=20,Values=Grid*Grid*3;
 const int Cell=BanScreen.JacketSize/Grid;
 // 낼 조건: 거리(1-내적)가 Near 아래이고 둘째와 Apart(밴한 카드는 DimApart) 넘게 벌어진다.
 // 개발용 화면에서 맞는 곡의 거리는 가운데 0.001·95% 0.02, 가장 가까운 틀린 곡은 0.14 위였다
 public const double Near=.30,Apart=.10,DimApart=.15;
 static bool Inside(int k){double c=(k+.5)/Grid;return c>.25&&c<.75;}
 static readonly int[] RimCells=Enumerable.Range(0,Grid*Grid).Where(i=>!(Inside(i/Grid)&&Inside(i%Grid))).ToArray();
 readonly int[] songs;readonly float[][] full,rim;
 public IReadOnlyList<int> Songs=>songs;
 public static BanJackets Load()=>new(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"data","ban-jackets.bin")));
 public BanJackets(byte[] data)
 {
  if(data.Length<16||data[0]!='B'||data[1]!='A'||data[2]!='N'||data[3]!='J'||BitConverter.ToInt32(data,4)!=1||BitConverter.ToInt32(data,8)!=Grid)throw new InvalidDataException("재킷 본의 꼴이 다릅니다.");
  int count=BitConverter.ToInt32(data,12);
  if(count<0||data.Length!=16+(long)count*(4+Values))throw new InvalidDataException("재킷 본의 길이가 다릅니다.");
  songs=new int[count];full=new float[count][];rim=new float[count][];
  for(int k=0,at=16;k<count;k++,at+=4+Values)
  {
   songs[k]=BitConverter.ToInt32(data,at);
   var v=new float[Values];for(int i=0;i<Values;i++)v[i]=(sbyte)data[at+4+i];
   rim[k]=Rim(v);Unit(v);full[k]=v;
  }
 }
 // 길이를 1 로. 평탄하면(값이 다 같으면) 0 으로 둔다: 어느 곡과도 닮지 않은 것이 된다
 static void Scale(float[] v)
 {
  double sum=0;foreach(var x in v)sum+=(double)x*x;
  if(sum<1e-3){Array.Clear(v);return;}
  float scale=(float)(1/Math.Sqrt(sum));for(int i=0;i<v.Length;i++)v[i]*=scale;
 }
 // 또렷한 카드용: 칸 전체에서 평균을 빼고 길이를 1 로
 static void Unit(float[] v)
 {
  double mean=0;foreach(var x in v)mean+=x;mean/=v.Length;
  for(int i=0;i<v.Length;i++)v[i]-=(float)mean;
  Scale(v);
 }
 // 밴한 카드용: 가운데(X 가 덮는 자리)를 뺀 칸에서 채널마다 평균을 빼고 길이를 1 로
 static float[] Rim(float[] v)
 {
  int n=RimCells.Length;var g=new float[n*3];
  for(int ch=0;ch<3;ch++)
  {
   double mean=0;for(int k=0;k<n;k++)mean+=v[RimCells[k]*3+ch];mean/=n;
   for(int k=0;k<n;k++)g[k*3+ch]=(float)(v[RimCells[k]*3+ch]-mean);
  }
  Scale(g);return g;
 }
 /// <summary>화면의 재킷 자리(왼쪽이 x)를 칸마다의 평균색(R,G,B)으로 만든다.</summary>
 public static float[] Cells(byte[] bgra,int x)
 {
  var v=new float[Values];const float n=Cell*Cell;
  for(int r=0;r<Grid;r++)for(int c=0;c<Grid;c++)
  {
   int sb=0,sg=0,sr=0;
   for(int y=0;y<Cell;y++)
   {
    int i=((BanScreen.JacketTop+r*Cell+y)*BanScreen.Width+x+c*Cell)*4;
    for(int k=0;k<Cell;k++,i+=4){sb+=bgra[i];sg+=bgra[i+1];sr+=bgra[i+2];}
   }
   int o=(r*Grid+c)*3;v[o]=sr/n;v[o+1]=sg/n;v[o+2]=sb/n;
  }
  return v;
 }
 static float Dot(float[] a,float[] b)
 {
  int w=System.Numerics.Vector<float>.Count,i=0;var sum=System.Numerics.Vector<float>.Zero;
  for(;i<=a.Length-w;i+=w)sum+=new System.Numerics.Vector<float>(a,i)*new System.Numerics.Vector<float>(b,i);
  float dot=System.Numerics.Vector.Sum(sum);for(;i<a.Length;i++)dot+=a[i]*b[i];
  return dot;
 }
 public BanMatch Match(byte[] bgra,int x,bool dim)=>Match(Cells(bgra,x),dim);
 /// <summary>칸마다의 평균색(Cells)을 본과 견준다. dim 이면 밴한 카드로 보고 가운데를 뺀 칸으로 견준다.</summary>
 public BanMatch Match(float[] cells,bool dim)
 {
  float[] v;float[][] table;
  if(dim){v=Rim(cells);table=rim;}else{v=(float[])cells.Clone();Unit(v);table=full;}
  int best=-1;double first=double.MinValue,second=double.MinValue;
  for(int k=0;k<table.Length;k++)
  {
   float dot=Dot(v,table[k]);
   if(dot>first){second=first;first=dot;best=k;}else if(dot>second)second=dot;
  }
  if(best<0)return new(null,-1,1,0);
  double distance=1-first,gap=table.Length>1?first-second:1;
  return new(distance<=Near&&gap>=(dim?DimApart:Apart)?songs[best]:null,songs[best],distance,gap);
 }
}

enum BanStep{Wait,Open,Fill,Close,Fail}

/// <summary>
/// 요청 하나가 화면을 이어 보며 다섯 칸을 정하고, 점수표를 열 때와 닫을 때를 알린다.
/// 칸마다 같은 값이 Reads 장 넘게, 첫 장과 끝 장이 Span 초 넘게 벌어져 읽혀야 그 칸을 정한다(리절트 등록의 ResultWatch 와 같은 규칙).
/// 사이에 읽히지 않는 장(커서, 연출)은 Gap 초까지 건너뛰어 잇고, 다른 값이 읽히면 처음부터 다시 센다.
/// 정해진 칸은 잠근다: 그 뒤에 다른 값이 읽혀도 바꾸지 않고, 재킷도 다시 견주지 않는다(Settled → BanScreen.Read). SCORE 모듈이 확정한 자리를 다시 찾지 않는 것과 같다.
/// Need 칸이 정해지면 정해진 칸만으로 연다(Open): 카드는 왼쪽부터 0.2초 간격으로 뜨고, 한 칸이 커서에 가려도 나머지는 바로 보여야 한다.
/// 누른 뒤 Wait 초까지 열지 못하면 끝낸다(Fail): 밴 화면이 아니다. 여는지를 기한보다 먼저 본다: Wait 초가 지난 뒤 처음 들어온 장에서 Need 칸이 정해지면 그 장으로는 연다
/// (늦어야 한 장이고 값은 같은 규칙으로 정한 것이다. 엄격히 막으면 사용자가 다시 눌러야 한다).
/// 연 뒤에도 이어 본다: 빈 칸이 정해지면 채우고(Fill), 띠가 Need 칸 넘게 보이지 않는 채로 Lost 초가 지나면 닫는다(Close).
/// 못 정한 칸은 닫을 때까지 계속 읽는다. 누른 뒤 Part 초가 지나도 정해지지 않은 칸은 화면에서 '인식 실패'로 보인다(그 뒤에 정해지면 채운다).
/// Part 는 3초다: 1.2초로 두면 카드가 뜨는 중에 누를 때 늦게 뜬 칸이 잠깐 '인식 실패'로 보인다.
/// </summary>
sealed class BanWatch
{
 public const int Reads=3,Need=3;
 public const double Span=.18,Gap=1.0,Part=3.0,Wait=2.0,Lost=.5;
 readonly double from;readonly bool songs;
 readonly (BanCard Value,int Count,double First,double Last)[] runs=new (BanCard,int,double,double)[BanScreen.Slots];
 double? lostAt;
 /// <summary>정해진 칸(왼쪽부터). 정해지지 않은 칸은 null.</summary>
 public BanCard?[] Cards{get;}=new BanCard?[BanScreen.Slots];
 public bool Opened{get;private set;}
 public bool Ended{get;private set;}
 /// <summary>정해지지 않은 칸을 '인식 실패'로 보일 때가 되었는가.</summary>
 public bool Late(double at)=>at-from>=Part;
 /// <summary>칸마다 이미 정해 잠갔는가. 화면을 읽을 때 이 칸의 재킷은 다시 견주지 않는다(BanScreen.Read 의 settled).</summary>
 public bool[] Settled=>Cards.Select(c=>c!=null).ToArray();
 /// <summary>from: 키를 누른 시각. songs: 곡까지 읽힌 칸만 정한다(재킷의 본이 없는 시험에서만 끈다).</summary>
 public BanWatch(double from,bool songs=true){this.from=from;this.songs=songs;}

 public BanStep Offer(double at,BanSight sight)
 {
  if(Ended)return Opened?BanStep.Close:BanStep.Fail;
  bool filled=false;
  for(int s=0;s<BanScreen.Slots;s++)
  {
   if(Cards[s]!=null)continue;   // 잠근 칸
   var card=sight.Cards[s];if(!(songs?card.Whole:card.Strip))continue;
   var value=card with{Note=""};ref var run=ref runs[s];
   if(run.Count==0||run.Value!=value||at-run.Last>Gap){run=(value,1,at,at);continue;}
   run.Count++;run.Last=at;
   if(run.Count>=Reads&&run.Last-run.First>=Span){Cards[s]=value;filled=true;}
  }
  int known=Cards.Count(c=>c!=null);
  if(!Opened)
  {
   if(known>=Need){Opened=true;return BanStep.Open;}
   if(at-from>=Wait){Ended=true;return BanStep.Fail;}
   return BanStep.Wait;
  }
  if(sight.Strips>=Need)lostAt=null;
  else{lostAt??=at;if(at-lostAt>=Lost){Ended=true;return BanStep.Close;}}
  return filled?BanStep.Fill:BanStep.Wait;
 }
}

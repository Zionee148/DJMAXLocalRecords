namespace LadderRecords;
// 밴 점수표(v1.3.0)의 자체 검사(--self-test). 화면 없이 볼 수 있는 것만 본다:
// 칸을 정하고 점수표를 열고 닫는 규칙(BanWatch), 그려 만든 띠에서 버튼·패턴이 읽히는지, 재킷을 본과 견주는 규칙(BanJackets)과 제품이 싣는 본이 곡 목록과 맞는지.
// 판독의 정확도는 영상 시험(tools\ban_test.py)이 본다
static class BanTests
{
 static readonly Dictionary<int,(int R,int G,int B)> Band=new(){[4]=(0,121,59),[5]=(42,143,175),[6]=(193,114,14),[8]=(68,72,171)};
 static readonly Dictionary<string,(int First,int Last,(int R,int G,int B) Color)> Box=new()
 {
  ["NORMAL"]=(101,159,(237,197,42)),["HARD"]=(112,149,(232,110,20)),["MAXIMUM"]=(96,163,(176,55,95)),["SC"]=(123,137,(180,24,112))
 };
 static void Fill(byte[] p,int x0,int y0,int x1,int y1,(int R,int G,int B) c,double dim=1)
 {
  for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++){int i=(y*BanScreen.Width+x)*4;p[i]=(byte)(c.B*dim);p[i+1]=(byte)(c.G*dim);p[i+2]=(byte)(c.R*dim);p[i+3]=255;}
 }
 /// <summary>한 칸의 띠를 그린다: 버튼 색의 바탕, 패턴 색의 상자 테두리, 어두운 안쪽, 글자가 차지하는 너비만큼의 덩이. shift 는 글자를 옆으로 민 화소 수.</summary>
 public static void Strip(byte[] p,int slot,int button,string pattern,double dim=1,int shift=0)
 {
  int x=BanScreen.Left[slot];var box=Box[pattern];
  Fill(p,x,590,x+180,622,Band[button],dim);
  Fill(p,x+90,594,x+170,618,box.Color,dim);Fill(p,x+92,596,x+168,616,(18,18,22),dim);
  Fill(p,x+box.First+shift,603,x+box.Last+1+shift,608,box.Color,dim);
 }

 public static void Run()
 {
  void Check(bool value,string name){if(!value)throw new Exception(name);}

  // 1. 그려 만든 띠: 버튼은 바탕의 색상, 패턴은 글자의 너비와 색으로 읽힌다. 흐려진(밴한) 카드도 같은 값으로 읽힌다
  var frame=new byte[BanScreen.Width*BanScreen.Height*4];
  Check(BanScreen.Read(frame).Cards.All(c=>c.Button==null&&c.Pattern==null),"a black screen reads as no strips");
  var buttons=new[]{4,5,6,8,4};var patterns=new[]{"NORMAL","HARD","MAXIMUM","SC","SC"};
  for(int s=0;s<BanScreen.Slots;s++)Strip(frame,s,buttons[s],patterns[s],s==4?.5:1);
  var sight=BanScreen.Read(frame);
  for(int s=0;s<BanScreen.Slots;s++)Check(sight.Cards[s].Button==buttons[s]&&sight.Cards[s].Pattern==patterns[s],$"drawn strip {s+1} reads as {buttons[s]}B {patterns[s]}");
  Check(sight.Strips==5,"all five drawn strips count as strips");
  foreach(var button in BanScreen.Buttons)foreach(var pattern in Box.Keys)
  {
   var one=new byte[frame.Length];Strip(one,2,button,pattern);var card=BanScreen.Read(one).Cards[2];
   Check(card.Button==button&&card.Pattern==pattern,$"every pairing of button and pattern reads: {button}B {pattern}");
  }
  // 글자의 자리가 어긋나거나(미끄러지며 뜨는 중) 패턴 색이 그 너비의 패턴과 다르면 패턴을 내지 않는다
  var moved=new byte[frame.Length];Strip(moved,0,4,"HARD",1,5);
  Check(BanScreen.Read(moved).Cards[0] is{Button:4,Pattern:null},"text five pixels off its place is not read as a pattern");
  var mixed=new byte[frame.Length];Strip(mixed,0,4,"MAXIMUM");Fill(mixed,BanScreen.Left[0]+92,596,BanScreen.Left[0]+168,616,(18,18,22));Fill(mixed,BanScreen.Left[0]+96,603,BanScreen.Left[0]+164,608,(237,197,42));
  Check(BanScreen.Read(mixed).Cards[0].Pattern==null,"text as wide as MAXIMUM in the colour of NORMAL is not read as either");
  var grey=new byte[frame.Length];Strip(grey,0,4,"SC");Fill(grey,BanScreen.Left[0]+40,594,BanScreen.Left[0]+89,620,(120,120,120));
  Check(BanScreen.Read(grey).Cards[0] is{Button:null,Pattern:"SC"},"a band without a button colour gives no button");

  // 2. 칸을 정하는 규칙: 같은 값이 세 장 넘게, 첫 장과 끝 장이 0.18초 넘게 벌어져야 한다. 세 칸이 정해지면 연다
  BanCard C(int song,int button=4,string pattern="SC")=>new(button,pattern,song,"");
  BanCard None=new(null,null,null,"band+box");
  BanSight S(params BanCard[] cards)=>new(cards.Concat(Enumerable.Repeat(None,BanScreen.Slots-cards.Length)).ToArray());
  var five=S(C(1),C(2),C(3),C(4),C(5));
  var watch=new BanWatch(0);
  Check(watch.Offer(0,five)==BanStep.Wait&&watch.Offer(.1,five)==BanStep.Wait,"two reads do not settle a card");
  Check(watch.Offer(.2,five)==BanStep.Open&&watch.Opened&&watch.Cards.All(c=>c!=null),"the third read settles all five cards and opens the sheet");
  Check(watch.Cards[3]==C(4),"a settled card keeps the song, button and pattern that were read");
  watch=new(0);
  Check(watch.Offer(0,five)==BanStep.Wait&&watch.Offer(.05,five)==BanStep.Wait&&watch.Offer(.1,five)==BanStep.Wait,"three reads within 0.18 seconds are not enough");
  Check(watch.Offer(.2,five)==BanStep.Open,"it opens once the reads span 0.18 seconds");
  // 카드는 왼쪽부터 차례로 뜬다: 세 칸이 정해지면 열고, 나머지는 정해지는 대로 채운다
  watch=new(0);var three=S(C(1),C(2),C(3));var two=S(C(1),C(2));
  Check(watch.Offer(0,two)==BanStep.Wait&&watch.Offer(.1,two)==BanStep.Wait&&watch.Offer(.2,two)==BanStep.Wait,"two settled cards do not open the sheet");
  Check(watch.Offer(.3,three)==BanStep.Wait&&watch.Offer(.4,three)==BanStep.Wait&&watch.Offer(.5,three)==BanStep.Open,"the third settled card opens it");
  Check(watch.Cards[3]==null&&watch.Cards[4]==null,"cards that are not settled stay empty");
  Check(watch.Offer(.6,five)==BanStep.Wait&&watch.Offer(.7,five)==BanStep.Wait&&watch.Offer(.8,five)==BanStep.Fill&&watch.Cards.All(c=>c!=null),"the remaining cards are filled in when they settle");
  Check(!watch.Late(2.9)&&watch.Late(3.0),"a card still empty 3 seconds after the key is shown as not recognised");
  // 정해진 칸은 잠근다: 뒤에 다른 값이 이어 읽혀도 바꾸지 않는다
  var swapped=S(C(9),C(2),C(3),C(4),C(5));
  Check(watch.Offer(.9,swapped)==BanStep.Wait&&watch.Offer(1.0,swapped)==BanStep.Wait&&watch.Offer(1.1,swapped)==BanStep.Wait&&watch.Offer(1.2,swapped)==BanStep.Wait&&watch.Cards[0]==C(1),"a settled card is locked: a different value read later does not replace it");
  Check(watch.Settled.All(x=>x),"settled cards are reported so their jackets are not matched again");
  // 다른 값이 끼면 처음부터 센다. 읽히지 않는 장은 1초까지 건너뛰어 잇는다
  watch=new(0);var other=S(C(9),C(2),C(3));
  Check(watch.Offer(0,three)==BanStep.Wait&&watch.Offer(.1,other)==BanStep.Wait&&watch.Offer(.2,three)==BanStep.Wait&&watch.Offer(.3,three)==BanStep.Wait,"a different song in between restarts the count for that card");
  Check(watch.Offer(.4,three)==BanStep.Open&&watch.Cards[0]==C(1),"the card settles after three reads in a row");
  watch=new(0);
  Check(watch.Offer(0,three)==BanStep.Wait&&watch.Offer(.3,S())==BanStep.Wait&&watch.Offer(.6,three)==BanStep.Wait&&watch.Offer(.9,three)==BanStep.Open,"an unread frame in between does not restart the count");
  // 곡이 읽히지 않은 칸은 정하지 않는다(띠만으로는 점수를 찾을 수 없다)
  watch=new(0);var bare=S(new BanCard(4,"SC",null,"jacket"),new BanCard(4,"SC",null,"jacket"),new BanCard(4,"SC",null,"jacket"));
  Check(watch.Offer(0,bare)==BanStep.Wait&&watch.Offer(.1,bare)==BanStep.Wait&&watch.Offer(.2,bare)==BanStep.Wait&&watch.Cards.All(c=>c==null),"a card without a song is never settled");
  // 밴 화면이 아니면 2초 뒤에 끝난다
  watch=new(10);
  Check(watch.Offer(10,S())==BanStep.Wait&&watch.Offer(11.9,two)==BanStep.Wait&&watch.Offer(12,two)==BanStep.Fail&&watch.Ended&&!watch.Opened,"without three settled cards the request ends two seconds after the key");
  Check(watch.Offer(12.1,five)==BanStep.Fail,"an ended request stays ended");
  // 연 뒤: 띠가 세 칸 넘게 보이지 않는 채로 0.5초가 지나면 닫는다. 잠깐 가린 것으로는 닫지 않는다
  watch=new(0);watch.Offer(0,five);watch.Offer(.1,five);Check(watch.Offer(.2,five)==BanStep.Open,"opened");
  Check(watch.Offer(.4,S())==BanStep.Wait&&watch.Offer(.6,five)==BanStep.Wait&&watch.Offer(.8,S())==BanStep.Wait&&watch.Offer(1.2,two)==BanStep.Wait,"a short loss of the strips does not close the sheet");
  Check(watch.Offer(1.35,two)==BanStep.Close&&watch.Ended,"half a second without three strips closes it");
  // 밴한 카드(흐림, X)는 띠가 그대로 읽히므로 닫지 않는다: 곡이 읽히지 않아도 띠는 센다
  watch=new(0);watch.Offer(0,five);watch.Offer(.1,five);watch.Offer(.2,five);
  for(double t=.4;t<3;t+=.2)Check(watch.Offer(t,bare)==BanStep.Wait,"strips without songs keep the sheet open");

  // 점수표의 칸: 최고 기록의 점수와 그 기록을 낸 날(이 PC 의 시간대). 시각이 없는 기록(가져온 기록 등)은 날이 비고('날짜 미상') 점수는 남는다
  var late=new DateTime(2026,12,2,23,59,0,DateTimeKind.Local);
  Check(BanCell.Of(new Play(1,"k",998112,late,PlaySource.Play),new Play(2,"k",912345,null,PlaySource.Collection))==new BanCell(998112,912345,false,new DateOnly(2026,12,2),null),"a cell carries the day of each best and no day for an undated one");
  Check(BanCell.Of(null,null)==new BanCell(null,null)&&BanSheetArt.DayText(null)==null&&BanSheetArt.DayText(new DateOnly(2025,8,4))=="2025-08-04","a cell without records has no days, and days are written yyyy-MM-dd");
  var utc=new DateTime(2026,11,2,23,30,0,DateTimeKind.Utc);
  Check(BanCell.Of(new Play(1,"k",990000,utc,PlaySource.Play),null).HardDay==DateOnly.FromDateTime(utc.ToLocalTime()),"a time kept in UTC is shown on this PC's day");

  // 3. 재킷 대조. 견주는 규칙은 만들어 낸 본으로 보고, 제품이 싣는 본(data\ban-jackets.bin)은 곡 목록과 맞는지를 본다
  (int,int,int) Rows(int r,int c)=>(20+r*11,200-r*8,60);
  (int,int,int) Columns(int r,int c)=>(200-c*9,40+c*10,120);
  (int,int,int) Checks(int r,int c)=>(r/4+c/4)%2==0?(230,220,60):(30,60,160);
  bool Middle(int r,int c)=>r>=5&&r<15&&c>=5&&c<15;
  (int,int,int) Core(int r,int c)=>Middle(r,c)?Checks(r,c):Rows(r,c);            // Rows 와 가운데만 다르다
  var book=new BanJackets(Book((11,Rows),(22,Columns),(33,Checks)));
  Check(book.Songs.SequenceEqual(new[]{11,22,33}),"the book lists its songs");
  var shot=new byte[frame.Length];Jacket(shot,0,Rows);Jacket(shot,1,Columns,.7,20);Jacket(shot,2,Checks,.48,0,true);
  Check(book.Match(shot,BanScreen.Left[0],false) is{Song:11,Distance:<.01},"a jacket is matched to its song");
  Check(book.Match(shot,BanScreen.Left[1],false).Song==22,"a jacket that is evenly darker and lifted is still matched");
  Check(book.Match(shot,BanScreen.Left[2],true).Song==33,"a banned jacket (half as bright, a cross over the middle) is matched by what shows around the middle");
  Check(book.Match(shot,BanScreen.Left[3],false).Song==null&&book.Match(shot,BanScreen.Left[3],true).Song==null,"an empty place is not matched to any song");
  var flat=new byte[frame.Length];Jacket(flat,0,(r,c)=>(120,120,120));
  Check(book.Match(flat,BanScreen.Left[0],false).Song==null&&book.Match(flat,BanScreen.Left[0],true).Song==null,"a flat picture is not matched to any song");
  var odd=new byte[frame.Length];Jacket(odd,0,(r,c)=>((r*37+c*91)%256,(r*53+c*17)%256,(r*29+c*71)%256));
  Check(book.Match(odd,BanScreen.Left[0],false).Song==null,"a picture that is not in the book is not matched");
  // 닮은 곡이 둘이면 내지 않는다: 그림이 같은 두 곡, 가운데만 다른 두 곡(밴한 카드에서는 가운데가 가려 가를 수 없다)
  var twins=new BanJackets(Book((11,Rows),(12,Rows),(22,Columns)));
  Check(twins.Match(shot,BanScreen.Left[0],false) is{Song:null,Distance:<.01},"two songs with the same picture are not told apart, so neither is given");
  var cores=new BanJackets(Book((11,Rows),(13,Core),(22,Columns)));
  var both=new byte[frame.Length];Jacket(both,0,Core);Jacket(both,1,Core,.48,0,true);
  Check(cores.Match(both,BanScreen.Left[0],false).Song==13,"songs that differ only in the middle are told apart on a clear card");
  Check(cores.Match(both,BanScreen.Left[1],true).Song==null,"and are not given on a banned card, where the middle is covered");
  bool Refused(byte[] data){try{_=new BanJackets(data);return false;}catch(InvalidDataException){return true;}}
  var raw=Book((11,Rows));
  Check(Refused(raw[..^1])&&Refused(new byte[16])&&Refused(raw.Select((b,i)=>i==8?(byte)12:b).ToArray()),"a book of the wrong length, mark or grid is refused");
  // 재킷은 띠가 읽힌 칸에서만 견준다. 곡 목록에 그 곡의 그 버튼·패턴이 없으면 곡을 내지 않는다
  var screen=new byte[frame.Length];
  Jacket(screen,0,Rows);Strip(screen,0,4,"SC");Jacket(screen,1,Columns);Jacket(screen,2,Checks,.48,0,true);Strip(screen,2,6,"HARD",.5);Jacket(screen,3,Rows);Strip(screen,3,8,"MAXIMUM");
  var read=BanScreen.Read(screen,book,(song,button,pattern)=>!(song==11&&button==8));
  Check(read.Cards[0] is{Button:4,Pattern:"SC",Song:11,Whole:true},"a card with its strip and jacket is read whole");
  Check(read.Cards[1] is{Strip:false,Song:null},"a jacket without a strip is not looked at");
  Check(read.Cards[2] is{Button:6,Pattern:"HARD",Song:33},"a banned card is read by its dimmed strip and what shows around the cross");
  Check(read.Cards[3] is{Button:8,Pattern:"MAXIMUM",Song:null,Note:"chart"},"a song without that button and pattern in the catalog is not given");
  Check(BanScreen.Read(screen).Cards[0] is{Strip:true,Song:null},"without a book only the strips are read");
  var locked=BanScreen.Read(screen,book,null,[true,false,true,false,false]);
  Check(locked.Cards[0] is{Button:4,Pattern:"SC",Song:null}&&locked.Cards[2] is{Button:6,Pattern:"HARD",Song:null}&&locked.Cards[3] is{Button:8,Pattern:"MAXIMUM",Song:11},"a settled card is read by its strip only, the others still by their jackets");
  // 제품이 싣는 본: 곡 목록의 곡마다 하나씩 있다(곡 목록을 갱신하면 본도 다시 만든다: tools\ban_jackets.py features)
  using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"data","catalog.json")));
  var listed=doc.RootElement.GetProperty("Songs").EnumerateArray().Select(s=>s.GetProperty("SourceId").GetInt32()).OrderBy(n=>n).ToArray();
  Check(BanJackets.Load().Songs.OrderBy(n=>n).SequenceEqual(listed),"the shipped jacket book has exactly the songs of the catalog");
 }

 /// <summary>재킷 본의 꼴로 만든다(tools\ban_jackets.py features 와 같은 꼴): 곡마다 칸의 색에서 평균을 빼고 -127~127 로 줄인 값.</summary>
 static byte[] Book(params (int Song,Func<int,int,(int R,int G,int B)> Paint)[] songs)
 {
  using var ms=new MemoryStream();using var w=new BinaryWriter(ms);
  w.Write("BANJ"u8);w.Write(1);w.Write(BanJackets.Grid);w.Write(songs.Length);
  foreach(var (song,paint) in songs)
  {
   var v=new double[BanJackets.Values];
   for(int r=0;r<BanJackets.Grid;r++)for(int c=0;c<BanJackets.Grid;c++){var k=paint(r,c);int o=(r*BanJackets.Grid+c)*3;v[o]=k.R;v[o+1]=k.G;v[o+2]=k.B;}
   double mean=v.Average(),peak=Math.Max(v.Max(x=>Math.Abs(x-mean)),1e-9);
   w.Write(song);foreach(var x in v)w.Write((sbyte)Math.Round((x-mean)/peak*127));
  }
  w.Flush();return ms.ToArray();
 }
 /// <summary>한 칸의 재킷을 그린다. gain·lift 는 밝기를 고르게 바꾸고, cross 는 가운데에 밴 표시(X)를 덮는다.</summary>
 static void Jacket(byte[] p,int slot,Func<int,int,(int R,int G,int B)> paint,double gain=1,int lift=0,bool cross=false)
 {
  int x=BanScreen.Left[slot],cell=BanScreen.JacketSize/BanJackets.Grid;
  for(int r=0;r<BanJackets.Grid;r++)for(int c=0;c<BanJackets.Grid;c++)
  {
   var k=paint(r,c);bool mark=cross&&r>=5&&r<15&&c>=5&&c<15&&(Math.Abs(r-c)<=1||Math.Abs(r+c-19)<=1);
   Fill(p,x+c*cell,BanScreen.JacketTop+r*cell,x+(c+1)*cell,BanScreen.JacketTop+(r+1)*cell,mark?(252,19,41):((int)(k.R*gain)+lift,(int)(k.G*gain)+lift,(int)(k.B*gain)+lift));
  }
 }
}

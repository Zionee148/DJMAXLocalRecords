using System.Text.Json;
namespace LadderRecords;
// 리절트 등록(v1.3.0)의 자체 검사(--self-test). 화면 없이 볼 수 있는 것만 본다:
// 최종값을 정하는 규칙(ResultWatch), 숫자 본 파일이 실려 있는지, 리절트 키가 설정 파일을 오가는지.
// 판독의 정확도는 영상 시험(tools\result_test.py), 주 화면의 흐름은 --result-flow-check 가 본다
static class ResultTests
{
 public static void Run()
 {
  void Check(bool value,string name){if(!value)throw new Exception(name);}
  const int V=987117;
  ResultSight S(int? value,ResultKind kind=ResultKind.Freestyle)=>new(value==null?ResultKind.None:kind,value,value==null?"none":"ok");

  // 1. 최종값: 같은 값이 세 장 넘게, 첫 장과 끝 장이 0.18초 넘게 벌어져야 한다
  var watch=new ResultWatch();
  Check(watch.Offer(0,S(412345))==null&&watch.Offer(.1,S(655000))==null&&watch.Offer(.2,S(871200))==null&&watch.Offer(.3,S(V))==null,"a rising score is never taken as the final value");
  Check(watch.Offer(.4,S(V))==null,"two reads of the same value are not enough");
  Check(watch.Offer(.5,S(V)) is (V,ResultKind.Freestyle),"the third read of the same value settles it");
  watch=new();
  Check(watch.Offer(0,S(V))==null&&watch.Offer(.05,S(V))==null&&watch.Offer(.1,S(V))==null,"three reads within 0.18 seconds are not enough (a fast capture must not settle on one moment)");
  Check(watch.Offer(.2,S(V)) is (V,ResultKind.Freestyle),"it settles once the reads span 0.18 seconds");
  // 사이에 읽히지 않는 장(팝업, 번지는 연출)은 1초까지 건너뛰어 잇는다
  watch=new();
  Check(watch.Offer(0,S(V))==null&&watch.Offer(.3,S(null))==null&&watch.Offer(.6,S(V))==null&&watch.Offer(.9,S(V)) is (V,ResultKind.Freestyle),"an unread frame in between does not restart the count");
  watch=new();
  Check(watch.Offer(0,S(V))==null&&watch.Offer(.1,S(V))==null&&watch.Offer(1.2,S(V))==null&&watch.Offer(1.3,S(V))==null,"a gap longer than one second restarts the count");
  Check(watch.Offer(1.4,S(V)) is (V,ResultKind.Freestyle),"after the restart three reads settle it again");
  // 다른 값이나 다른 화면 종류가 끼면 처음부터 센다
  watch=new();
  Check(watch.Offer(0,S(V))==null&&watch.Offer(.1,S(V))==null&&watch.Offer(.2,S(V+1))==null&&watch.Offer(.3,S(V))==null&&watch.Offer(.4,S(V))==null,"a different value in between restarts the count");
  Check(watch.Offer(.5,S(V)) is (V,ResultKind.Freestyle),"the value settles after three reads in a row");
  watch=new();
  Check(watch.Offer(0,S(V,ResultKind.Round))==null&&watch.Offer(.1,S(V,ResultKind.Round))==null&&watch.Offer(.2,S(V,ResultKind.Final))==null&&watch.Offer(.3,S(V,ResultKind.Final))==null,"the same number on a different kind of screen restarts the count");
  Check(watch.Offer(.4,S(V,ResultKind.Final)) is (V,ResultKind.Final),"the settled value carries the kind of screen it was read on");
  // 라운드 표가 값이 든 채로 갑자기 나타나면(바로 앞까지 표가 없었다) 0.5초 넘게 이어져야 낸다:
  // 2라운드 표의 첫 프레임은 1라운드 표와 같은 모습이라, 거기서 게임이 멈추면 앞 라운드의 값이 이어져 읽힌다
  ResultSight Row(string note)=>new(ResultKind.Round,null,note);
  ResultSight Round(int number)=>S(number,ResultKind.Round);
  watch=new();
  Check(watch.Offer(0,S(null))==null&&watch.Offer(1,Round(V))==null&&watch.Offer(1.1,Round(V))==null&&watch.Offer(1.2,Round(V))==null&&watch.Offer(1.3,Round(V))==null&&watch.Offer(1.4,Round(V))==null,"a round table that pops up with its value already on it does not settle within 0.5 seconds");
  Check(watch.Offer(1.6,Round(V)) is (V,ResultKind.Round),"it settles once the value has stayed for 0.5 seconds");
  // 처음 뜨는 표는 빈 줄을 먼저 보인다: 그 뒤에 나타난 값은 보통대로 세 장에 정한다
  watch=new();
  Check(watch.Offer(0,S(null))==null&&watch.Offer(.1,Row("row1:empty"))==null&&watch.Offer(.2,Row("row1:empty"))==null&&watch.Offer(.3,Round(V))==null&&watch.Offer(.4,Round(V))==null&&watch.Offer(.5,Round(V)) is (V,ResultKind.Round),"a value that appears on a table already seen settles after three reads");
  // 2라운드 표: 앞 라운드의 값이 한 장 → 상자가 줄어드는 장 → 빈 줄 → 새 값. 앞 라운드의 값은 내지 않고 새 값은 보통대로 정한다
  watch=new();
  Check(watch.Offer(0,S(null))==null&&watch.Offer(.1,Round(V-1))==null&&watch.Offer(.2,Row("row1:next"))==null&&watch.Offer(.5,Row("row2:empty"))==null&&watch.Offer(.9,Round(V))==null&&watch.Offer(1.0,Round(V))==null,"the one-frame look of the previous round is not taken");
  Check(watch.Offer(1.1,Round(V)) is (V,ResultKind.Round),"the next round's value settles after three reads");
  // 요청의 첫 장부터 값이 보이면(표가 떠 있을 때 누름) 보통대로 정한다. 떠 있는 표가 한 장 안 보였다가 다시 보이는 것도 갑자기 나타난 것이 아니다
  watch=new();
  Check(watch.Offer(0,Round(V))==null&&watch.Offer(.1,Round(V))==null&&watch.Offer(.2,Round(V)) is (V,ResultKind.Round),"a table that is already up when the key is pressed settles after three reads");
  watch=new();
  Check(watch.Offer(0,Round(V))==null&&watch.Offer(.1,S(null))==null&&watch.Offer(.2,Round(V))==null&&watch.Offer(.3,Round(V)) is (V,ResultKind.Round),"a table missed for one frame has not popped up");
  // 표가 1초 넘게 안 보였다가 값이 든 채로 다시 나타나면 갑자기 나타난 것이다
  watch=new();
  Check(watch.Offer(0,Row("row1:empty"))==null&&watch.Offer(1.5,Round(V))==null&&watch.Offer(1.6,Round(V))==null&&watch.Offer(1.7,Round(V))==null&&watch.Offer(1.8,Round(V))==null,"a table that comes back after more than a second has popped up");
  Check(watch.Offer(2.1,Round(V)) is (V,ResultKind.Round),"and settles after 0.5 seconds");
  // 최종 RESULT 는 이 조건을 받지 않는다(줄이 차례로 뜨고 셋째 줄이 정해질 때까지 값을 내지 않아 앞 라운드의 모습이 없다)
  watch=new();
  Check(watch.Offer(0,S(null))==null&&watch.Offer(.1,S(V,ResultKind.Final))==null&&watch.Offer(.2,S(V,ResultKind.Final))==null&&watch.Offer(.3,S(V,ResultKind.Final)) is (V,ResultKind.Final),"the rule is for round tables only");

  // 2. 숫자 본: 세 글꼴(결과창 프리스타일 fs, 프리매치 fm, 점수표 tab)이 실려 있고, 아무것도 없는 화면에서는 아무것도 읽지 않는다
  var bank=ResultDigits.Load();var blank=new float[ResultDigits.Wide*ResultDigits.High];
  foreach(var font in new[]{"fs","fm","tab"})Check(bank.Match(font,blank,.6).Score<ResultScreen.MinScore,"the digit templates of "+font+" are bundled and an empty shape matches none");
  var black=new byte[ResultScreen.Width*ResultScreen.Height*4];
  foreach(var side in new[]{ResultSide.Left,ResultSide.Right})Check(ResultScreen.Read(black,side,bank) is {Kind:ResultKind.None,Value:null},"a black frame reads as no result screen ("+side+")");

  // 3. 리절트 키: 기본은 Ctrl+F7 이고 다섯 동작의 기본 키와 겹치지 않는다
  var standard=Hotkeys.ResultDefault();
  Check(standard is {Name:Hotkeys.ResultName,Key:Keys.F7,Modifiers:2}&&Hotkeys.Defaults().All(h=>h.Key!=standard.Key||h.Modifiers!=standard.Modifiers),"the result key defaults to Ctrl+F7, apart from the five default keys");
  // 설정 파일: 고른 적이 없으면 적지 않는다(이 기능이 없는 버전이 쓰던 파일과 모양이 같다). 고른 조합과 '지정 안 함'은 적히고 그대로 읽힌다
  string folder=Path.Combine(AppContext.BaseDirectory,"test-data",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
  try
  {
   string path=Path.Combine(folder,"preferences.json");
   new UserOptions(Dark:true,Scale:125).Save(path);
   Check(!File.ReadAllText(path).Contains("ResultKey")&&UserOptions.Load(path) is {Dark:true,Scale:125,ResultKey:null},"an unchosen result key is not written to the options file");
   var chosen=new Hotkey(Hotkeys.ResultName,Keys.F6,2|4);
   (UserOptions.Load(path) with{ResultKey=chosen}).Save(path);
   Check(UserOptions.Load(path) is {Dark:true,Scale:125,ResultKey:var kept}&&kept==chosen,"a chosen result key is written and read back with the other options");
   (UserOptions.Load(path) with{ResultKey=new Hotkey(Hotkeys.ResultName,Keys.None,0)}).Save(path);
   Check(UserOptions.Load(path).ResultKey is {Key:Keys.None,Modifiers:0},"'not assigned' is kept as a key of None, apart from never chosen");
   // v1.2.x 가 쓴 파일(ResultKey 가 없다)
   File.WriteAllText(path,"{\"Fullscreen\":false,\"DiagnosticImages\":true,\"Dark\":false,\"Small\":false,\"Sender\":null,\"Scale\":150}");
   Check(UserOptions.Load(path) is {DiagnosticImages:true,Dark:false,Scale:150,ResultKey:null},"an options file from before this feature loads with no result key chosen");
   // 이 기능이 없는 버전은 모르는 값을 버리고 다시 적는다: 그 파일을 새 버전이 읽으면 고른 적 없는 것(기본 키)으로 돌아간다
   using var old=JsonDocument.Parse(File.ReadAllText(path));
   Check(!old.RootElement.TryGetProperty("ResultKey",out _),"the old file has no result key");
  }
  finally{try{Directory.Delete(folder,true);}catch{}}
 }
}

using System.Text.Json;
namespace LadderRecords;
// 컬렉션 팩별 가져오기를 창 없이 검사한다(--self-test): 카테고리 표와 곡 목록, 팩 견주기, 적용의 범위(고른 팩 밖의 기록은 그대로),
// '선택한 팩 목록에 없던 곡' 검수의 모델, 판독 검수의 범위. 합성 기록만 쓰고 실행 파일 옆의 test-data 아래에만 쓴다. 결과는 collection-pack-validation.txt
static class CollectionPackTests
{
 public static void Run(Catalog catalog)
 {
  var notes=new List<string>();void Check(bool value,string name){if(!value)throw new Exception(name);notes.Add("PASS: "+name);}
  bool Throws(Action action){try{action();return false;}catch(InvalidOperationException){return true;}}
  string root=Path.Combine(AppContext.BaseDirectory,"test-data","collection-pack-"+Guid.NewGuid().ToString("N"));
  string At(string name){string dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return Path.Combine(dir,"records.json");}

  // 1. 카테고리 표와 지금 곡 목록
  {
   var problems=CollectionPacks.Problems(catalog);
   Check(problems.Count==0,"the category table matches the catalog"+(problems.Count>0?": "+string.Join(" / ",problems):""));
   Check(CollectionPacks.All.Count==27&&CollectionPacks.All.Sum(p=>CollectionPacks.Songs(catalog,p).Count())==catalog.Songs.Count,"27 categories, and every song of the catalog is in exactly one of them");
   Check(CollectionPacks.Of("PLI3")?.Name=="PLI"&&CollectionPacks.Of("EZ2")?.Name=="MUSIC GAME"&&CollectionPacks.Of("TEK")?.Name=="VARIETY"&&CollectionPacks.Of("없는 팩")==null&&CollectionPacks.Named("FAVORITE")==null&&CollectionPacks.Named("ALL")==null,
    "a bundle category holds several packs; FAVORITE and ALL are not in the table");
   var first=CollectionPacks.All[0];var scope=CollectionPacks.Scope(catalog,first);
   Check(first.Name=="RESPECT V"&&scope.Name=="RESPECT V"&&scope.Songs.Count==catalog.Songs.Count(s=>s.Pack=="RV")&&catalog.Songs.Where(s=>s.Pack=="RV").All(scope.Has),"a scope holds the songs of its category");
  }

  // 2. 팩 견주기(읽은 화면의 곡이 고른 팩의 곡인가)
  {
   Song S(string id,string name,string pack)=>new(id,0,name,"artist "+id,pack,new List<Chart>{new(4,"SC")});
   var x=S("x","Voyage","T1");var y=S("y","Voyage","VE2");var z=S("z","Other","RV");var w=S("w","Other","R");
   var scope=new CollectionScope("TECHNIKA 1",new[]{"x"});
   SongJudge J(Song? song,params Song[] candidates){var j=new SongJudge{Song=song};j.Candidates.AddRange(candidates);return j;}
   Check(CollectionPacks.Fit(J(x,x),scope)==PackFit.In&&CollectionPacks.Fit(J(z,z),scope)==PackFit.Out,"a settled song is in or out by its own pack");
   Check(CollectionPacks.Fit(J(null,x,y),scope)==PackFit.Unsure&&CollectionPacks.Fit(J(null,y,z),scope)==PackFit.Out,"same-name candidates: unsure while one of them is in the pack, out when none is");
   Check(CollectionPacks.Fit(new SongJudge{TitleUnclear=true},scope)==PackFit.Unsure&&CollectionPacks.Fit(J(null),scope)==PackFit.Unsure&&CollectionPacks.Fit(new SongJudge{TitleUnclear=true,Candidates={z}},scope)==PackFit.Unsure,"an unclear title or no candidate is never called another pack's song");
   Check(CollectionPacks.OtherName(J(z,z))=="RESPECT V"&&CollectionPacks.OtherName(J(null,y))=="V EXTENSION 2"&&CollectionPacks.OtherName(J(null,z,w))==null,"the other category is named when the candidates agree on one");
  }

  // 적용과 검수에 쓰는 합성 곡 목록: a·b·d 는 고른 팩(p), c 는 다른 팩(q). a 는 SC·HARD 두 패턴
  var songA=new Song("a",0,"A","artist a","p",new List<Chart>{new(4,"SC"),new(4,"HARD")});var songB=new Song("b",0,"B","artist b","p",new List<Chart>{new(4,"SC"),new(5,"SC")});
  var songC=new Song("c",0,"C","artist c","q",new List<Chart>{new(4,"SC")});var songD=new Song("d",0,"D","artist d","p",new List<Chart>{new(4,"SC")});
  var small=new Catalog("test",DateTime.UtcNow,new List<Song>{songA,songB,songC,songD});var charts=CollectionPlan.Charts(small);
  var pack=new CollectionScope("PACK",new[]{"a","b","d"});
  Selection Chart(string song,string judge,string pattern="SC",int button=4)=>new(song,button,pattern,judge,0);
  var a=Chart("a","노말");var aHd=Chart("a","노말","HARD");var b=Chart("b","노말");var b5=Chart("b","노말","SC",5);var bHard=Chart("b","하드");var c=Chart("c","노말");
  var t=new DateTime(2026,12,7,10,0,0,DateTimeKind.Utc);
  Play Insert(RecordStore store,Selection chart,int score,DateTime? at,string source){var profile=store.Active;var row=new Play(profile.NextSeq++,chart.Key,score,at,source);profile.Plays.Add(row);store.Save();return row;}
  string Rows(RecordStore store,string song)=>JsonSerializer.Serialize(store.Active.Plays.Where(p=>CollectionOutcome.SongOf(p.Key)==song).OrderBy(p=>p.Seq));
  // 고른 팩의 b 와 다른 팩의 c 에 같은 모양의 기록을 둔다: 컬렉션 줄, V아카이브, 옛 RATE, 컬렉션보다 높은 직접 저장
  RecordStore Fill(string name)
  {
   var store=new RecordStore(At(name));
   Insert(store,a,990000,null,PlaySource.Collection);
   foreach(var chart in new[]{b,c}){Insert(store,chart,980000,null,PlaySource.Collection);Insert(store,chart,985000,null,PlaySource.VArchive);Insert(store,chart,970000,null,PlaySource.OldRate);store.Add(chart,999500,t);}
   return store;
  }
  CollectionOutcome Read(RecordStore store,CollectionScope? scope,params string[] seen)
  {
   var o=new CollectionOutcome{ProfileId=store.Active.Id,Scope=scope};o.Seen.UnionWith(seen);
   if(seen.Contains("a")){o.Values[a.Key]=995000;o.Values[aHd.Key]=null;}
   return o;
  }

  // 3. 적용의 범위: 고른 팩 밖의 기록은 어느 셈에도 들지 않고, 모두 골라 적용해도 그대로다
  {
   var store=Fill("scope");string before=Rows(store,"c");
   var o=Read(store,pack,"a");o.Values[c.Key]=1;   // 범위 밖의 값이 섞여 들어와도 쓰지 않는다
   var plan=CollectionPlan.Make(store,charts,o);
   Check(plan.Scope==pack&&plan.UpdateCount==1&&plan.Updates[0].After!.Score==995000&&plan.AddCount==0,"the read song is updated");
   Check(plan.Drops.Count==1&&plan.Drops[0].Row.Key==b.Key&&plan.Drops[0].Why==CollectionDrop.NotInList,"a pack song that was not in the list loses its collection row; the other pack's row is not a drop");
   Check(plan.VArchive.Select(p=>p.Key).SequenceEqual(new[]{b.Key})&&plan.OldRate.Select(p=>p.Key).SequenceEqual(new[]{b.Key}),"the bulk deletes hold only the pack's rows");
   Check(plan.Higher.Count>0&&plan.Higher.All(h=>CollectionOutcome.SongOf(h.Row.Key)=="b")&&!plan.Read.Keys.Any(k=>CollectionOutcome.SongOf(k)=="c"),"the higher-than-collection candidates are the pack's only, and no key of the other pack is reckoned");
   var choices=new CollectionChoices{DeleteVArchive=true,DeleteOldRate=true};foreach(var h in plan.Visible(choices))choices.Higher.Add(h.Row);
   var saved=store.ImportCollection(o,charts,plan,choices);
   Check(saved.State==CollectionSave.Saved&&Rows(store,"c")==before&&!store.Active.Plays.Any(p=>CollectionOutcome.SongOf(p.Key)=="b"),"with every delete chosen: the pack's unseen song is emptied, the other pack's rows are byte-for-byte the same");
   // 같은 기록을 전체 가져오기로 셈하면 다른 팩의 곡도 목록에 없는 곡이다(범위가 셈을 가른다)
   var whole=Fill("whole");var all=CollectionPlan.Make(whole,charts,Read(whole,null,"a"));
   Check(all.Scope==null&&all.Drops.Count==2&&all.VArchive.Count==2&&all.OldRate.Count==2,"the same records without a scope: both unseen songs are reckoned");
   Check(CollectionDoneView.Reason(CollectionDrop.NotInList,null,"PACK")=="PACK 목록에 이 곡이 없습니다."&&CollectionDoneView.Reason(CollectionDrop.NotInList,null)=="전곡을 읽은 목록에 이 곡이 없습니다.","the drop reason names the category when a pack was read");
  }

  // 4. 선택한 팩 목록에 없던 곡: 모델과 고른 것의 적용
  {
   var store=Fill("missing");store.Add(b,999000,t.AddMinutes(1));store.Add(bHard,999900,t.AddMinutes(2));store.Add(b5,960000,t);   // 하드판정의 판은 노말 최고보다 높아야 노말에 보인다
   var o=Read(store,pack,"a");
   Check(CollectionMissing.From(Read(store,null,"a"),store,small)==null,"no such review without a scope");
   var missing=CollectionMissing.From(o,store,small)!;
   Check(missing.Songs.Select(s=>s.Song.Id).SequenceEqual(new[]{"b"})&&missing.Head=="선택한 팩 목록에 없던 곡 (1곡)"&&missing.Pack=="PACK",
    "only the pack's unseen song with normal-judge records is listed: not the read song, not the other pack's song, not the pack song without a record");
   Check(missing.Note=="PACK 목록에서 이 곡을 찾지 못했습니다. LR에 저장된 노말판정 기록을 확인해 주세요."&&missing.Songs[0].Keep&&missing.Status=="기존 기록 유지 1곡 · 컬렉션에 기록 없음으로 처리 0곡","the note names the category, and keeping is the default");
   var rows=missing.Songs[0].Lines;
   Check(rows.Count==6&&rows[0] is {Value:"999,900점"}&&rows[0].Source.StartsWith("하드판정에서 반영")&&rows[1]==new MissingLine("4B · SC","999,500점","직접 저장 외 1건")&&rows.Take(5).All(r=>r.Pattern=="4B · SC")&&rows[5] is {Pattern:"5B · SC",Value:"960,000점",Source:"직접 저장"},
    "one line per pattern and source, the best first, with the count of the other plays of that source ["+string.Join(" / ",rows.Select(r=>$"{r.Pattern} {r.Value} {r.Source}"))+"]");
   Check(rows.Any(r=>r is {Source:"컬렉션",Value:"980,000점"})&&rows.Any(r=>r is {Source:"V아카이브",Value:"98.50%"})&&rows.Any(r=>r.Value=="97.00%"&&r.Source.Contains("RATE")),"every source is shown: a hard play shown on normal, collection, V-Archive and an old RATE row as rates");
   // 판독 검수에서 보호한 후보 곡은 이번 목록에 나온 곡이다
   var guarded=Read(store,pack,"a");guarded.ProtectedSongs.Add("b");guarded.Seen.Add("b");
   Check(CollectionMissing.From(guarded,store,small)!.Songs.Count==0,"a song protected in the read review is not listed again");
   // 유지: 곡 전체를 보호한다(자동 삭제·일괄 삭제·개별 후보 어디에도 없다)
   string before=Rows(store,"b");var kept=missing.Apply(o);var keepPlan=CollectionPlan.Make(store,charts,kept);
   Check(!ReferenceEquals(kept,o)&&!o.ProtectedSongs.Contains("b")&&kept.Scope==pack&&kept.Guards(b.Key)&&kept.Guards(bHard.Key)&&kept.Seen.Contains("b")&&kept.Values[a.Key]==995000,"keeping makes a copy that protects the whole song");
   Check(keepPlan.Drops.Count==0&&keepPlan.VArchive.Count==0&&keepPlan.OldRate.Count==0&&keepPlan.Higher.Count==0&&keepPlan.UpdateCount==1,"a kept song is in no reckoning");
   var all=new CollectionChoices{DeleteVArchive=true,DeleteOldRate=true};
   Check(store.ImportCollection(kept,charts,keepPlan,all).State==CollectionSave.Saved&&Rows(store,"b")==before,"applying with the bulk deletes on leaves the kept song's rows as they were");
   // 기록 없음으로 처리: 전체 가져오기에서 목록에 없던 곡과 같게 셈한다
   missing.Songs[0].Keep=false;var dropped=missing.Apply(o);var dropPlan=CollectionPlan.Make(store,charts,dropped);
   Check(missing.Status=="기존 기록 유지 0곡 · 컬렉션에 기록 없음으로 처리 1곡"&&!dropped.Guards(b.Key)&&dropPlan.Drops.Any(d=>d.Row.Key==b.Key&&d.Why==CollectionDrop.NotInList)&&dropPlan.VArchive.Count==1&&dropPlan.Higher.Any(h=>h.Row.Key==bHard.Key),
    "treating it as no record: the collection row is dropped, and the other rows become delete candidates (a hard play shown on normal too)");
   Check(Throws(()=>CollectionMissing.From(new CollectionOutcome{ProfileId="other",Scope=pack},store,small)),"a result of another profile is refused");
  }

  // 5. 판독 검수의 범위: 후보는 고른 팩의 곡만, 안내 글, 결과에 범위가 실린다
  {
   CellRead Blank()=>new("",0,0,0);CellRead Sure(string text)=>new(text,0,100,100);
   ScanItem Item(Song? song,IEnumerable<Song> candidates,params (int Cell,CellRead Read)[] cells)
   {
    var reads=Enumerable.Range(0,16).Select(_=>Blank()).ToArray();foreach(var (cell,read) in cells)reads[cell]=read;
    var judge=new SongJudge{Song=song};judge.Candidates.AddRange(candidates);
    return new ScanItem{Shot=new ShotRead(new Mask(1,1),null,reads,null,new Mask(1,1)),Judge=judge,Sure=Enumerable.Repeat(true,16).ToArray(),Questions=song==null?1:0};
   }
   // SC 의 칸: 4B 12, 5B 13
   var twin=Item(null,new[]{songD,songC},(12,Sure("995000")));var lost=Item(null,new[]{songC},(12,Sure("960000")));
   var result=new ScanResult{End=ScanEnd.Done,Scope=pack,Items={Item(songA,new[]{songA},(12,Sure("990000"))),twin,lost}};
   var review=CollectionReview.From(result);var gTwin=review.Groups.Single(g=>g.Item==twin);var gLost=review.Groups.Single(g=>g.Item==lost);
   Check(review.Scope==pack&&gTwin.Candidates.SequenceEqual(new[]{songD})&&gLost.Candidates.Count==0,"candidates of another pack are left out");
   Check(review.NotFoundNote==CollectionReview.NotFoundIn("PACK")&&review.NotFoundText.Contains("게임의 카테고리와 선택한 팩(PACK)이 같은지")&&review.NotFoundText.Contains("‘업데이트 확인’"),"the not-found note asks to compare the game's category with the chosen pack first");
   gTwin.Chosen=songD;gLost.Chosen=songC;
   Check(review.CanConfirm&&Throws(()=>review.Outcome("p")),"a song of another pack cannot be confirmed (the picker does not offer it)");
   gLost.Chosen=songB;var outcome=review.Outcome("p");
   Check(outcome.Scope==pack&&outcome.Seen.SetEquals(new[]{"a","b","d"})&&outcome.Covers("b")&&!outcome.Covers("c"),"the review's result carries the scope");
   var whole=CollectionReview.From(new ScanResult{End=ScanEnd.Done,Items={Item(null,new[]{songD,songC},(12,Sure("995000")))}});
   Check(whole.Scope==null&&whole.Groups[0].Candidates.Count==2&&whole.NotFoundText==CollectionReview.NotFound,"without a scope the review is as before");
   // 확인할 것이 없는 결과: 범위가 실리고, 고른 팩의 곡이 아닌 곡이 든 결과는 받지 않는다
   var clean=CollectionOutcome.From(new ScanResult{End=ScanEnd.Done,Scope=pack,Items={Item(songA,new[]{songA},(12,Sure("990000")))}},"p");
   Check(clean.Scope==pack&&clean.Values[a.Key]==990000&&Throws(()=>CollectionOutcome.From(new ScanResult{End=ScanEnd.Done,Scope=pack,Items={Item(songC,new[]{songC},(12,Sure("990000")))}},"p")),"a clean result carries the scope, and one holding another pack's song is refused");
  }
  File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"collection-pack-validation.txt"),string.Join("\n",notes));
 }
}

using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
namespace LadderRecords;
// 개발용 검사(Debug 빌드에만 들어간다): 카테고리(필터)를 바꿔 가며 찍은 녹화를 제품의 판독(CollectionReader)으로 읽어, 필터마다 어떤 곡이 어떤 차례로 보였는지 적는다.
//
//   DJMAXLocalRecords.exe --collection-pack-read <녹화> <첫 프레임> <끝 프레임> <결과 폴더>
//
// 결과 폴더에 남기는 것:
//   segments.json  필터가 그대로인 구간마다: 프레임 범위, 필터 자리의 금색 글자 그림(구간의 프레임들의 다수결. Mask.Unpack 의 형식)
//   seg-NN.png     그 구간의 필터 자리를 자른 그림(사람이 이름을 붙일 때 본다)
//   visits.json    구간 안에서 머문 곡마다 읽은 것(제목, 후보, 16칸, BEST, 서로 다른 두 프레임이 같은 값을 냈는지)
//   frames.tsv     프레임마다: MUSIC DATA 인가, 필터 자리의 금색 화소 수, 구간의 이름 그림과 다른 화소 수·그 그림에서 사라진 화소 수,
//                  고른 줄의 띠와 그 위·아래 줄의 값(첫 곡·마지막 곡까지 갔는지 볼 때 쓴다), 읽힌 구간(읽지 않고 버린 프레임은 -1)
// 곡을 가르는 법은 --collection-read-check 와 같다(제목이나 칸의 그림이 두 프레임 이어서 달라지면 다른 곡이다).
// 이름이 같은 곡은 여기서 정하지 않고 후보를 그대로 적는다. 팩과 견주는 셈은 여기서 하지 않는다.
//
//   DJMAXLocalRecords.exe --collection-pack-rules <visits.json> <구간 이름 파일> <결과 파일>
//      읽어 둔 방문마다 팩 선택의 규칙(CollectionReader.OnlyInside, CollectionPacks.Fit)을 카테고리 모두로 견준다
//   DJMAXLocalRecords.exe --collection-pack-frames <녹화> <frames.tsv> <구간 이름 파일> <결과 파일>
//      구간에 든 프레임마다 ALL 판정의 숫자(CollectionScreen.FilterDiffer)와, 빈 카테고리(FAVORITE)의 고른 줄·목록 글자 수를 잰다
// 구간 이름 파일: 한 줄에 "번호 이름"
[SupportedOSPlatform("windows10.0.19041")]
static partial class CollectionChecks
{
 // 필터 이름의 자리: ALL 의 그림(CollectionScreen.AllFilter)과 같은 왼쪽 위에서 오른쪽으로 넓힌다(가장 긴 이름까지). 다음 필터의 흐린 글자는 금색 문턱에 들지 않는다
 const int NameWidth=300,NameHeight=CollectionScreen.FilterHeight,NameGold=60,NameSame=80,NameStable=6,NameAway=3;
 const double NameLost=0.35;
 static Mask FilterName(CollectionFrame f)
 {
  var m=new Mask(NameWidth,NameHeight);
  for(int y=0;y<NameHeight;y++)for(int x=0;x<NameWidth;x++){int i=((CollectionScreen.FilterY+y)*CollectionFrame.Width+CollectionScreen.FilterX+x)*4;m.Bits[y*NameWidth+x]=f.Bytes[i+2]>140&&f.Bytes[i+2]-f.Bytes[i]>70;}
  return m;
 }
 /// <summary>구간의 필터 이름 그림(was)에 있던 금색 화소 가운데 지금 화면(now)에서 금색이 아닌 것의 수. 뒤로 지나가는 빛은 금색 화소를 더하기만 하므로 이 수를 올리지 않는다</summary>
 static int Missing(Mask was,Mask now){int n=0;for(int i=0;i<was.Bits.Length;i++)if(was.Bits[i]&&!now.Bits[i])n++;return n;}
 /// <summary>여러 화면에 모두 있는 금색 화소(구간의 이름 그림으로 쓴다. 한두 화면에만 있던 빛은 빠진다)</summary>
 static Mask Common(IEnumerable<Mask> masks){var m=new Mask(NameWidth,NameHeight);Array.Fill(m.Bits,true);foreach(var o in masks)for(int i=0;i<m.Bits.Length;i++)m.Bits[i]&=o.Bits[i];return m;}
 static string Pack(bool[] bits){var bytes=new byte[(bits.Length+7)/8];for(int i=0;i<bits.Length;i++)if(bits[i])bytes[i>>3]|=(byte)(0x80>>(i&7));return Convert.ToBase64String(bytes);}

 public static void PackRead(Catalog catalog,string video,int first,int last,string folder)
 {
  Directory.CreateDirectory(folder);
  var reader=new CollectionReader(catalog,CollectionData.Load());
  var segments=new List<object>();var visits=new List<object>();var rows=new List<(int Index,string Text)>();var fed=new Dictionary<int,int>();
  Mask? name=null;int seg=-1,segStart=0,segEnd=0,segFrames=0,nameGold=0;var votes=new int[NameWidth*NameHeight];
  Mask? candidate=null;var held=new List<(FrameRead Read,Mask Name)>();int away=0;
  var current=new List<FrameRead>();int pending=0;
  void CloseVisit()
  {
   if(current.Count>0)
   {
    var v=Decide(reader,current);var j=v.Judge;var t=v.Shot.Title;
    visits.Add(new{seg,start=v.Start,end=v.End,title=t?.Text,cost=t?.Cost,second=t?.Second,secondCost=t?.SecondCost,song=j.Song?.Id,candidates=j.Candidates.Select(s=>s.Id).ToList(),likely=j.Likely.Select(s=>s.Id).ToList(),
     needsArtist=j.NeedsArtist,titleUnclear=j.TitleUnclear,patternsDiffer=j.PatternsDiffer,
     cells=v.Shot.Cells.Select(c=>c.Blank?"":c.None?"-":c.Number?c.Text:"?"+c.Text).ToList(),sure=CollectionReader.SureCells(v.Shot),costs=v.Shot.Cells.Select(c=>c.Cost).ToList(),margins=v.Shot.Cells.Select(c=>c.Margin==int.MaxValue?-1:c.Margin).ToList(),
     best=v.Shot.Best,twice=v.Twice});
   }
   current=new();pending=0;
  }
  void CloseSegment()
  {
   CloseVisit();if(seg<0)return;
   var major=new bool[votes.Length];for(int i=0;i<votes.Length;i++)major[i]=2*votes[i]>segFrames;
   segments.Add(new{id=seg,start=segStart,end=segEnd,frames=segFrames,gold=major.Count(b=>b),width=NameWidth,height=NameHeight,mask=Pack(major)});
  }
  void Feed(FrameRead now,Mask g)
  {
   segEnd=now.Index;segFrames++;fed[now.Index]=seg;for(int i=0;i<votes.Length;i++)if(g.Bits[i])votes[i]++;
   if(current.Count==0){current.Add(now);return;}
   if(Changed(current[0],now)){if(++pending>=2){var moved=current[^1];current.RemoveAt(current.Count-1);CloseVisit();current.Add(moved);current.Add(now);return;}}else pending=0;
   current.Add(now);
  }
  foreach(var (index,bytes) in Frames(video,first,last))
  {
   var frame=new CollectionFrame(bytes);var g=FilterName(frame);int gold=g.Count(),bar=CollectionScreen.Bar(frame),differ=name==null?-1:g.Differ(name),miss=name==null?-1:Missing(name,g);bool music=CollectionScreen.IsMusicData(frame);
   rows.Add((index,$"{index}\t{(music?1:0)}\t{gold}\t{differ}\t{miss}\t{bar}\t{(bar<0?-2:CollectionScreen.RowAbove(frame,bar))}\t{(bar<0?-2:CollectionScreen.RowBelow(frame,bar))}"));
   if(!music||gold<NameGold){away++;continue;}   // 필터 이름이 없다(MUSIC DATA 가 아니거나 필터가 바뀌는 중)
   var now=new FrameRead(index,CollectionScreen.Title(frame),Enumerable.Range(0,16).Select(i=>CollectionScreen.Cell(frame,i/4,i%4)).ToArray(),CollectionScreen.Best(frame),CollectionScreen.Category(frame));
   // 같은 이름: 그림이 거의 같거나, 구간의 이름 그림에서 사라진 금색이 NameLost 몫을 넘지 않는다. 뒤로 지나가는 빛은 금색을 더하기만 하고, 긴 제목은 이름 위로 흰 글자가 지나가 금색을 조금 지운다
   // (`카트라이더, 크레이지아케이드, 버블파이터 Main theme ~CHUCK Remix~` 에서 VARIETY 의 746화소 가운데 130화소쯤). 다른 카테고리로 넘어갈 때는 이름이 옆으로 미끄러져 대부분이 사라진다
   if(name!=null&&(differ<=NameSame||miss<=nameGold*NameLost)&&away<NameAway){away=0;candidate=null;held.Clear();Feed(now,g);continue;}
   // 지금 구간의 필터와 다르거나, 이름이 NameAway 프레임 넘게 사라졌다가 돌아왔다(이름이 숫자 하나만 다른 필터는 그림으로는 같게 보일 수 있어, 미끄러져 들어온 것 자체를 경계로 삼는다):
   // 같은 그림이 NameStable 프레임 이어지면 새 구간으로 본다(미끄러져 들어오는 동안의 화면은 서로 달라 버려진다). 그래도 잘못 갈린 구간은 팩과 견줄 때 이름으로 다시 잇는다
   away++;
   if(candidate==null||g.Differ(candidate)>NameSame){candidate=g;held.Clear();}
   held.Add((now,g));
   if(held.Count<NameStable)continue;
   CloseSegment();seg++;name=Common(held.Select(h=>h.Name));nameGold=name.Count();away=0;segStart=held[0].Read.Index;segFrames=0;votes=new int[NameWidth*NameHeight];
   SavePng(Path.Combine(folder,$"seg-{seg:00}.png"),Crop(frame,CollectionScreen.FilterX-40,CollectionScreen.FilterY-6,NameWidth+60,NameHeight+12),NameWidth+60,NameHeight+12);
   foreach(var h in held)Feed(h.Read,h.Name);
   candidate=null;held.Clear();
  }
  CloseSegment();
  File.WriteAllText(Path.Combine(folder,"segments.json"),JsonSerializer.Serialize(segments));
  File.WriteAllText(Path.Combine(folder,"visits.json"),JsonSerializer.Serialize(visits));
  var log=new StringBuilder("frame\tmusic\tgold\tdiffer\tmiss\tbar\tabove\tbelow\tseg\n");
  foreach(var (index,text) in rows)log.Append(text).Append('\t').Append(fed.TryGetValue(index,out int s)?s:-1).Append('\n');
  File.WriteAllText(Path.Combine(folder,"frames.tsv"),log.ToString());
 }
}

[SupportedOSPlatform("windows10.0.19041")]
static partial class CollectionChecks
{
 static Dictionary<int,string> SegmentNames(string path)=>File.ReadAllLines(path).Select(l=>l.Trim()).Where(l=>l.Length>0).Select(l=>l.Split(' ',2)).ToDictionary(p=>int.Parse(p[0]),p=>p[1].Trim());
 /// <summary>
 /// 읽어 둔 방문마다 팩 선택의 규칙을 카테고리 모두로 견준다. 방문의 곡은 판독이 정한 곡, 정하지 못했으면 빈칸의 자리·카테고리와 맞는 후보 하나(Likely)로 안다.
 /// 제 카테고리를 골랐을 때는 모두 받아들여야 하고(다른 팩의 곡으로 보면 가져오기가 멈춘다), 다른 카테고리를 골랐을 때는 한 번도 받아들이면 안 된다.
 /// 규칙이 정하지 못하고 아티스트를 읽어야 하는 방문은 제품이 전체 가져오기와 같은 길로 아티스트를 읽는다: 여기서는 맞게 읽힌다고 보고 그 뒤의 판정을 적는다
 /// </summary>
 public static void PackRules(Catalog catalog,string visitsPath,string namesPath,string reportPath)
 {
  var names=SegmentNames(namesPath);var byId=catalog.Songs.ToDictionary(s=>s.Id);var scopes=CollectionPacks.All.Select(p=>CollectionPacks.Scope(catalog,p)).ToList();
  var notes=new List<string>();int failed=0;void Check(bool ok,string name){if(!ok)failed++;notes.Add((ok?"PASS: ":"FAIL: ")+name);}
  using var doc=JsonDocument.Parse(File.ReadAllText(visitsPath));
  int visits=0,own=0,ownDirect=0,ownByPack=0,ownByArtist=0,other=0,otherOut=0,otherByArtist=0,all=0,allIn=0,allOut=0;
  var unknown=new List<string>();var wrong=new List<string>();var byPack=new SortedSet<string>();var byArtist=new SortedSet<string>();var artistThenOut=new SortedSet<string>();var perOwn=new SortedDictionary<int,int>();
  foreach(var v in doc.RootElement.EnumerateArray())
  {
   int seg=v.GetProperty("seg").GetInt32();string segName=names[seg];visits++;
   Song? Get(JsonElement e)=>e.ValueKind==JsonValueKind.String&&byId.TryGetValue(e.GetString()!,out var s)?s:null;
   List<Song> Many(string name)=>v.GetProperty(name).EnumerateArray().Select(Get).Where(s=>s!=null).Select(s=>s!).ToList();
   var song=Get(v.GetProperty("song"));var candidates=Many("candidates");var likely=Many("likely");
   bool needsArtist=v.GetProperty("needsArtist").GetBoolean(),titleUnclear=v.GetProperty("titleUnclear").GetBoolean(),patternsDiffer=v.GetProperty("patternsDiffer").GetBoolean();
   string label=$"{segName} {v.GetProperty("start").GetInt32()}~{v.GetProperty("end").GetInt32()} '{v.GetProperty("title").GetString()}'";
   var truth=song??(likely.Count==1?likely[0]:null);
   if(truth==null){unknown.Add(label);continue;}
   foreach(var scope in scopes)
   {
    var judge=new SongJudge{Song=song,NeedsArtist=needsArtist,TitleUnclear=titleUnclear,PatternsDiffer=patternsDiffer};judge.Candidates.AddRange(candidates);judge.Likely.AddRange(likely);
    var settled=CollectionReader.OnlyInside(judge,scope);if(settled!=null)judge.Song=settled;
    var fit=CollectionPacks.Fit(judge,scope);bool artist=fit==PackFit.Unsure&&judge.Song==null&&needsArtist;
    if(artist)fit=scope.Has(truth)?PackFit.In:PackFit.Out;
    bool inside=scope.Has(truth),right=fit==(inside?PackFit.In:PackFit.Out)&&(settled==null||settled.Id==truth.Id);
    if(!right)wrong.Add($"{label} × {scope.Name}: {fit}{(settled!=null?$", 팩으로 정한 곡 {settled.Name}({settled.Pack})":string.Empty)}, 실제 곡 {truth.Name}({truth.Pack})");
    string title=$"{truth.Name}({truth.Pack})";
    if(segName=="ALL"){all++;if(inside)allIn++;else allOut++;}
    else if(segName==scope.Name){own++;perOwn[seg]=perOwn.GetValueOrDefault(seg)+1;if(settled!=null){ownByPack++;byPack.Add(title);}else if(artist){ownByArtist++;byArtist.Add(title);}else ownDirect++;}
    else{other++;if(artist){otherByArtist++;artistThenOut.Add($"{title}×{scope.Name}");}else otherOut++;}
   }
  }
  Check(unknown.Count==0,$"방문 {visits}개의 곡을 모두 안다(판독이 정한 곡, 또는 빈칸의 자리와 맞는 후보 하나){(unknown.Count==0?string.Empty:": "+string.Join(" / ",unknown))}");
  Check(wrong.Count==0,$"방문 × 카테고리 {scopes.Count}개 = {own+other+all}쌍에서 규칙이 틀린 것 {wrong.Count}{(wrong.Count==0?string.Empty:": "+string.Join(" / ",wrong.Take(40)))}");
  notes.Add($"제 카테고리를 골랐을 때 {own}쌍(구간 {perOwn.Count}개): 모두 받아들인다. 제목만으로 {ownDirect}, 팩으로 정함 {ownByPack}({string.Join(", ",byPack)}), 아티스트를 읽어야 함 {ownByArtist}({string.Join(", ",byArtist)})");
  notes.Add($"다른 카테고리를 골랐을 때 {other}쌍: 한 번도 받아들이지 않는다. 그 화면에서 바로 멈춤 {otherOut}, 아티스트를 읽은 뒤 멈춤 {otherByArtist}({string.Join(", ",artistThenOut)})");
  notes.Add($"ALL 구간의 방문 {all}쌍: 고른 팩의 곡이라 받아들임 {allIn}, 아니라 멈춤 {allOut}");
  notes.Add(failed==0?"모두 통과":$"실패 {failed}");File.WriteAllLines(reportPath,notes);if(failed>0)Environment.ExitCode=2;
 }
 /// <summary>
 /// 녹화의 프레임으로 팩 선택이 쓰는 두 판정의 숫자를 잰다. ALL 판정: ALL 구간의 프레임은 모두 ALL 로(FilterDiffer 가 FilterNear 이하), 다른 카테고리의 프레임은 한 장도 ALL 로 보이지 않아야 한다.
 /// 빈 카테고리(FAVORITE): 고른 줄의 띠가 없고 목록의 글자 수가 ShownInk 이하여야 한다. 곡이 있는 카테고리는 띠가 있는 프레임(열 장에 한 장)의 목록 글자 수를 견줄 값으로 적는다
 /// </summary>
 public static void PackFrames(string video,string framesPath,string namesPath,string reportPath)
 {
  var names=SegmentNames(namesPath);var segOf=new Dictionary<int,int>();
  foreach(string line in File.ReadLines(framesPath).Skip(1)){var p=line.Split('\t');if(p.Length>=9)segOf[int.Parse(p[0])]=int.Parse(p[8]);}
  var notes=new List<string>();int failed=0;void Check(bool ok,string name){if(!ok)failed++;notes.Add((ok?"PASS: ":"FAIL: ")+name);}
  var per=new SortedDictionary<int,(int Frames,int Min,int Max)>();
  int emptyFrames=0,emptyBars=0,emptyListMax=0,emptyTitleMin=int.MaxValue,emptyTitleMax=0,listMin=int.MaxValue,listSeen=0;
  foreach(var (index,bytes) in Frames(video,segOf.Keys.Min(),segOf.Keys.Max()))
  {
   if(!segOf.TryGetValue(index,out int seg)||seg<0)continue;
   var frame=new CollectionFrame(bytes);int differ=CollectionScreen.FilterDiffer(frame);
   per[seg]=per.TryGetValue(seg,out var was)?(was.Frames+1,Math.Min(was.Min,differ),Math.Max(was.Max,differ)):(1,differ,differ);
   if(names[seg]=="FAVORITE")
   {
    emptyFrames++;if(CollectionScreen.Bar(frame)>=0)emptyBars++;emptyListMax=Math.Max(emptyListMax,CollectionScreen.ListSign(frame).Count());
    int title=CollectionScreen.TitleSign(frame).Count();emptyTitleMin=Math.Min(emptyTitleMin,title);emptyTitleMax=Math.Max(emptyTitleMax,title);
   }
   else if(index%10==0&&CollectionScreen.Bar(frame)>=0){listSeen++;listMin=Math.Min(listMin,CollectionScreen.ListSign(frame).Count());}
  }
  var allSegs=per.Where(p=>names[p.Key]=="ALL").ToList();var others=per.Where(p=>names[p.Key]!="ALL").ToList();
  Check(allSegs.Count>0&&allSegs.All(p=>p.Value.Max<=CollectionScreen.FilterNear),$"ALL 구간 {allSegs.Count}개의 프레임 {allSegs.Sum(p=>p.Value.Frames)}장이 모두 ALL 로 보인다(그림과 다른 화소의 최댓값 {allSegs.Max(p=>p.Value.Max)}, 문턱 {CollectionScreen.FilterNear} 이하)");
  var nearest=others.OrderBy(p=>p.Value.Min).First();
  Check(others.All(p=>p.Value.Min>CollectionScreen.FilterNear),$"다른 카테고리 구간 {others.Count}개의 프레임 {others.Sum(p=>p.Value.Frames)}장은 한 장도 ALL 로 보이지 않는다(가장 가까운 것 {names[nearest.Key]} 의 {nearest.Value.Min}, 문턱 {CollectionScreen.FilterNear} 초과)");
  Check(emptyFrames>0&&emptyBars==0&&emptyListMax<=CollectionScan.ShownInk,$"빈 카테고리(FAVORITE)의 프레임 {emptyFrames}장: 고른 줄의 띠가 보인 것 {emptyBars}장, 목록의 글자 수 최대 {emptyListMax}(문턱 {CollectionScan.ShownInk} 이하), 제목 줄의 글자 수 {emptyTitleMin}~{emptyTitleMax}(직전 카테고리의 곡이 남아 있다)");
  Check(listSeen>0&&listMin>CollectionScan.ShownInk,$"곡이 있는 카테고리의 띠가 있는 프레임 {listSeen}장(열 장에 한 장): 목록의 글자 수 최소 {listMin}(문턱 {CollectionScan.ShownInk} 초과)");
  foreach(var (seg,v) in per)notes.Add($"구간 {seg} {names[seg]}: 프레임 {v.Frames}, ALL 그림과 다른 화소 {v.Min}~{v.Max}");
  notes.Add(failed==0?"모두 통과":$"실패 {failed}");File.WriteAllLines(reportPath,notes);if(failed>0)Environment.ExitCode=2;
 }
}

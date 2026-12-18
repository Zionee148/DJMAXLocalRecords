namespace LadderRecords;
// 컬렉션 가져오기의 '팩 선택': 게임의 COLLECTION → PLAY INFO → MUSIC DATA 에서 Space 로 연 상세 점수 화면의 카테고리(←·→ 로 바꾼다)와,
// 그 카테고리의 목록에 나오는 곡 목록의 팩(Song.Pack).
// 게임의 카테고리 가운데 ALL 과 FAVORITE 를 뺀 28개에 곡 목록의 팩 46개를 나눠 넣는다. 팩 하나는 카테고리 하나에만 들고,
// 한 카테고리에 여러 팩이 드는 것은 MUSIC GAME·VARIETY·PLI 셋이다.
// 차례와 구성은 카테고리마다 첫 곡부터 마지막 곡까지 찍은 녹화를 제품의 판독으로 읽어 맞췄다.
// FAVORITE 는 팩이 아니라 사용자가 고른 곡이라 넣지 않는다.
// 곡 목록에 새 팩이 생기면 여기에 넣는다. 넣지 않으면 자체 검사(--self-test)와 곡 목록 검사(--catalog-update-check)가 실패한다.

/// <summary>게임의 카테고리 하나: 게임에 보이는 이름과 그 목록에 나오는 팩</summary>
sealed record CollectionPack(string Name,string[] Packs)
{
 public override string ToString()=>Name;
}

/// <summary>가져올 범위: 고른 카테고리의 이름과 그 곡들(전체 가져오기에는 범위가 없다: null)</summary>
sealed class CollectionScope
{
 public string Name{get;}
 public IReadOnlySet<string> Songs{get;}
 public CollectionScope(string name,IEnumerable<string> songs){Name=name;Songs=songs.ToHashSet(StringComparer.Ordinal);}
 public bool Has(string songId)=>Songs.Contains(songId);
 public bool Has(Song song)=>Songs.Contains(song.Id);
}

/// <summary>읽은 화면의 곡이 고른 팩의 곡인가. Unsure 는 화면만으로 정하지 못한 것이다(제목이 또렷하지 않거나, 이름이 같은 곡 가운데 고른 팩의 곡이 있다)</summary>
enum PackFit{In,Out,Unsure}

static class CollectionPacks
{
 /// <summary>게임에 보이는 차례대로(ALL 과 FAVORITE 는 뺀다)</summary>
 public static readonly IReadOnlyList<CollectionPack> All=new CollectionPack[]
 {
  new("RESPECT V",new[]{"RV"}),new("RESPECT",new[]{"R"}),new("V STAGE",new[]{"VS1"}),
  new("V LIBERTY 5",new[]{"VL5"}),new("V LIBERTY 4",new[]{"VL4"}),new("V LIBERTY 3",new[]{"VL3"}),new("V LIBERTY 2",new[]{"VL2"}),new("V LIBERTY",new[]{"VL"}),
  new("V EXTENSION 5",new[]{"VE5"}),new("V EXTENSION 4",new[]{"VE4"}),new("V EXTENSION 3",new[]{"VE3"}),new("V EXTENSION 2",new[]{"VE2"}),new("V EXTENSION",new[]{"VE"}),
  new("TECHNIKA TUNE Q",new[]{"TQ"}),new("TECHNIKA 3",new[]{"T3"}),new("TECHNIKA 2",new[]{"T2"}),new("TECHNIKA 1",new[]{"T1"}),
  new("EMOTIONAL S.",new[]{"ES"}),new("TRILOGY",new[]{"TR"}),new("BLACK SQUARE",new[]{"BS"}),new("CLAZZIQUAI",new[]{"CE"}),
  new("PORTABLE 3",new[]{"P3"}),new("PORTABLE 2",new[]{"P2"}),new("PORTABLE 1",new[]{"P1"}),
  new("MUSIC GAME",new[]{"ARC","CHU","CY","DM","EZ2","GC","MD","OGK"}),
  new("VARIETY",new[]{"GG","BA","DNF","ESTI","FAL","GF","MAP","NXN","TEK"}),
  new("PLI",new[]{"PLI1","PLI2","PLI3","PLI4"}),
  new("CLEARPASS+",new[]{"CP"}),
 };
 /// <summary>그 팩의 곡이 나오는 카테고리. 표에 없는 팩이면 null</summary>
 public static CollectionPack? Of(string pack)=>All.FirstOrDefault(c=>Array.IndexOf(c.Packs,pack)>=0);
 public static CollectionPack? Named(string name)=>All.FirstOrDefault(c=>c.Name==name);
 public static IEnumerable<Song> Songs(Catalog catalog,CollectionPack pack)=>catalog.Songs.Where(s=>Array.IndexOf(pack.Packs,s.Pack)>=0);
 public static CollectionScope Scope(Catalog catalog,CollectionPack pack)=>new(pack.Name,Songs(catalog,pack).Select(s=>s.Id));

 /// <summary>표와 곡 목록이 어긋난 것(없으면 빈 목록): 어느 카테고리에도 없는 팩, 두 카테고리에 든 팩, 곡이 하나도 없는 카테고리, 이름이 같은 카테고리</summary>
 public static List<string> Problems(Catalog catalog)
 {
  var problems=new List<string>();
  foreach(string pack in catalog.Songs.Select(s=>s.Pack).Distinct().OrderBy(p=>p,StringComparer.Ordinal))
  {
   int n=All.Count(c=>Array.IndexOf(c.Packs,pack)>=0);
   if(n==0)problems.Add($"곡 목록의 팩 {pack} 이 컬렉션 카테고리 표에 없음");else if(n>1)problems.Add($"팩 {pack} 이 카테고리 {n}개에 들어 있음");
  }
  foreach(var c in All)if(!Songs(catalog,c).Any())problems.Add($"카테고리 {c.Name} 에 곡 목록의 곡이 없음");
  foreach(var g in All.GroupBy(c=>c.Name).Where(g=>g.Count()>1))problems.Add($"카테고리 이름 {g.Key} 이 {g.Count()}번 나옴");
  return problems;
 }

 /// <summary>
 /// 읽은 화면의 곡이 고른 팩의 곡인가. 곡이 정해졌으면 그 곡의 팩으로, 정해지지 않았으면 제목의 후보로 본다:
 /// 제목이 또렷하고 후보가 모두 다른 팩의 곡이면 다른 팩의 곡이다. 후보 가운데 고른 팩의 곡이 하나라도 있으면 여기서 정하지 않는다
 /// </summary>
 public static PackFit Fit(SongJudge judge,CollectionScope scope)
 {
  if(judge.Song!=null)return scope.Has(judge.Song)?PackFit.In:PackFit.Out;
  if(judge.TitleUnclear||judge.Candidates.Count==0)return PackFit.Unsure;
  return judge.Candidates.Any(scope.Has)?PackFit.Unsure:PackFit.Out;
 }
 /// <summary>다른 팩의 곡이 나왔을 때 안내에 쓰는 그 곡의 카테고리 이름. 후보가 여러 카테고리에 걸치면 null</summary>
 public static string? OtherName(SongJudge judge)
 {
  var songs=judge.Song!=null?new List<Song>{judge.Song}:judge.Candidates;
  var names=songs.Select(s=>Of(s.Pack)?.Name).Distinct().ToList();
  return names.Count==1?names[0]:null;
 }
}

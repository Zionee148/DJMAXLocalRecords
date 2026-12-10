using System.Drawing.Drawing2D;
namespace LadderRecords;
// 컬렉션 가져오기의 '선택한 팩 목록에 없던 곡' 검수(팩 선택으로 읽었을 때만).
// 고른 팩의 곡인데 게임 목록에 나오지 않았고(읽은 곡도, 판독 검수에서 보호한 후보 곡도 아니다) LR 에 노말판정 기록이 있는 곡을 곡 단위로 올린다.
// 출처는 가리지 않는다(컬렉션·직접 저장·수동 등록·V아카이브·옛 RATE·노말에 반영된 하드·맥스). 노말판정 기록이 없는 곡은 올리지 않는다.
// 곡마다 한 번 고른다: 기존 기록 유지(기본) / 컬렉션에 기록 없음으로 처리. 판독 검수 다음의 따로 한 화면이고 허용 건수에 세지 않는다.
// 유지를 고른 곡은 곡 전체를 보호한다(추가·갱신·자동 삭제·일괄 삭제·개별 후보 어디에도 들지 않는다). 기록 없음을 고른 곡은 전체 가져오기에서 목록에 없던 곡과 같게 셈한다.

/// <summary>검수의 한 줄: 그 곡의 노말판정 패턴 하나에 한 출처로 저장된 가장 높은 기록(같은 출처의 판이 더 있으면 출처 뒤에 '외 N건')</summary>
sealed record MissingLine(string Pattern,string Value,string Source);

sealed class MissingSong
{
 public required Song Song{get;init;}
 public required string Title{get;init;}
 public List<MissingLine> Lines{get;}=new();
 /// <summary>기존 기록 유지(기본). 거짓이면 컬렉션에 기록 없음으로 처리</summary>
 public bool Keep{get;set;}=true;
}

sealed class CollectionMissing
{
 public const string KeepText="기존 기록 유지",DropText="컬렉션에 기록 없음으로 처리";
 /// <summary>고른 카테고리의 이름</summary>
 public string Pack{get;}
 public IReadOnlyList<MissingSong> Songs{get;}
 CollectionMissing(string pack,List<MissingSong> songs){Pack=pack;Songs=songs;}
 public string Head=>$"선택한 팩 목록에 없던 곡 ({Songs.Count}곡)";
 /// <summary>곡마다 곡명 아래에 적는 글</summary>
 public string Note=>$"{Pack} 목록에서 이 곡을 찾지 못했습니다. LR에 저장된 노말판정 기록을 확인해 주세요.";
 public string Status{get{int keep=Songs.Count(s=>s.Keep);return $"{KeepText} {keep}곡 · {DropText} {Songs.Count-keep}곡";}}

 /// <summary>
 /// 읽은 결과(판독 검수를 거쳤으면 그 결과)와 지금 프로필의 기록에서 만든다(읽기만 한다). 전체 가져오기면 null.
 /// 곡은 곡 목록의 차례, 줄은 그 곡의 패턴 차례이고 한 패턴 안에서는 높은 기록이 먼저다
 /// </summary>
 public static CollectionMissing? From(CollectionOutcome outcome,RecordStore store,Catalog catalog)
 {
  if(outcome.Scope==null)return null;
  var profile=store.Active;if(profile.Id!=outcome.ProfileId)throw new InvalidOperationException("결과를 읽은 프로필이 지금 프로필이 아니다");
  var songs=new List<MissingSong>();
  foreach(var song in catalog.Songs)
  {
   if(!outcome.Scope.Has(song)||outcome.Seen.Contains(song.Id))continue;
   var entry=new MissingSong{Song=song,Title=OverlayText.Title(catalog,song)};
   foreach(var chart in song.Charts)
   {
    string key=CollectionOutcome.Key(song.Id,chart.Button,chart.Pattern);
    var bySource=store.History(key,profile).GroupBy(p=>CollectionDoneView.Source(p,key)).Select(g=>(Best:g.Aggregate((a,b)=>RecordStore.Ahead(b,a)?b:a),Count:g.Count(),Source:g.Key)).ToList();
    bySource.Sort((a,b)=>RecordStore.Ahead(a.Best,b.Best)?-1:1);
    foreach(var (best,count,source) in bySource)entry.Lines.Add(new(CollectionDoneView.Pattern(key),CollectionDoneView.Value(best),count>1?$"{source} 외 {count-1}건":source));
   }
   if(entry.Lines.Count>0)songs.Add(entry);
  }
  return new CollectionMissing(outcome.Scope.Name,songs);
 }
 /// <summary>고른 것을 읽은 결과에 더한다: 유지를 고른 곡을 보호한다(기록 없음을 고른 곡은 그대로 두면 목록에 없는 곡으로 셈해진다)</summary>
 public CollectionOutcome Apply(CollectionOutcome outcome)=>outcome.Keeping(Songs.Where(s=>s.Keep).Select(s=>s.Song.Id));
}

/// <summary>검수 표의 자리(100% 때의 값). 줄의 너비는 표에서 세로 스크롤 막대의 자리를 뺀 것(판독 검수의 표와 같다)</summary>
static class MissingColumns
{
 public const int Table=ReviewColumns.Table,Line=ReviewColumns.Line,Edge=14,TitleTall=58,LineTall=26,Bottom=10;
 public static readonly (string Name,int X)[] All={("패턴",30),("저장된 점수",190),("출처",360)};
}

/// <summary>표의 머리글(옅은 바탕, 아래 선). 창이 뜨기 전에 만들어 창과 함께 커진다</summary>
sealed class MissingHead:Control
{
 public MissingHead(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);TabStop=false;Margin=Padding.Empty;}
 protected override void OnPaint(PaintEventArgs e)
 {
  var g=e.Graphics;g.Clear(Theme.Field);float k=Width/(float)MissingColumns.Table;
  using(var line=new Pen(Theme.Line)){g.DrawLine(line,0,Height-1,Width,Height-1);g.DrawRectangle(line,0,0,Width-1,Height-1);}
  var font=Ink.Body(12f,true);float baseline=Ink.Baseline(Height/2f,font);
  foreach(var (name,x) in MissingColumns.All)Ink.Draw(g,new[]{new InkPart(name,font,Theme.Text)},x*k,baseline);
 }
}

/// <summary>
/// 검수의 곡 하나: 첫 줄에 곡명과 오른쪽의 선택 둘, 그 아래 안내 글, 그 아래 저장된 기록 줄들(패턴 / 저장된 점수 / 출처).
/// 모두 직접 그린다(창이 뜬 뒤에 만들어도 창의 배수에 맞게: 자리는 제 너비로, 글자는 Ink 가 맞춘다). 선택은 누르거나 ←·→·Space 로 바꾼다
/// </summary>
sealed class MissingCard:Control
{
 public readonly MissingSong Song;readonly string note;readonly Action changed;
 RectangleF keepBox,dropBox;
 public MissingCard(MissingSong song,string note,float unit,Action changed)
 {
  Song=song;this.note=note;this.changed=changed;
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
  TabStop=true;Margin=Padding.Empty;AccessibleRole=AccessibleRole.Grouping;
  Size=new((int)Math.Round(MissingColumns.Line*unit),(int)Math.Round((MissingColumns.TitleTall+song.Lines.Count*MissingColumns.LineTall+MissingColumns.Bottom)*unit));
  Describe();
 }
 /// <summary>화면 읽기 프로그램과 개발용 검사가 읽는 글</summary>
 internal string Spoken=>$"{Song.Title}. {note} {string.Join(", ",Song.Lines.Select(l=>$"{l.Pattern} {l.Value} {l.Source}"))}. 선택: {(Song.Keep?CollectionMissing.KeepText:CollectionMissing.DropText)}";
 void Describe(){Text=Spoken;AccessibleName=Spoken;}
 /// <summary>선택을 바꾼다(개발용 검사도 쓴다)</summary>
 internal void Pick(bool keep)
 {
  if(Song.Keep==keep)return;
  Song.Keep=keep;Describe();Invalidate();if(IsHandleCreated)AccessibilityNotifyClients(AccessibleEvents.NameChange,-1);changed();
 }
 float K=>Width/(float)MissingColumns.Line;
 /// <summary>선택 둘의 자리(오른쪽 끝에서부터: 기록 없음으로 처리, 그 왼쪽에 기존 기록 유지)</summary>
 void Place()
 {
  float k=K,ring=16*k,gap=7*k,middle=20*k;var font=Ink.Body(13f);
  float dropWidth=ring+gap+Ink.Width(new[]{new InkPart(CollectionMissing.DropText,font,Theme.Text)}),keepWidth=ring+gap+Ink.Width(new[]{new InkPart(CollectionMissing.KeepText,font,Theme.Text)});
  float right=Width-MissingColumns.Edge*k;
  dropBox=new RectangleF(right-dropWidth,middle-13*k,dropWidth,26*k);keepBox=new RectangleF(dropBox.Left-20*k-keepWidth,middle-13*k,keepWidth,26*k);
 }
 protected override void OnPaint(PaintEventArgs e)
 {
  var g=e.Graphics;g.Clear(Theme.Table);float k=K;Place();
  using(var line=new Pen(Theme.RowLine))g.DrawLine(line,0,Height-1,Width,Height-1);
  if(Focused){using var ring=new Pen(Theme.Accent,Math.Max(1,Theme.S(2)));int w=(int)ring.Width;g.DrawRectangle(ring,w/2,w/2,Width-w-1,Height-w-2);}
  Option(g,keepBox,CollectionMissing.KeepText,Song.Keep);Option(g,dropBox,CollectionMissing.DropText,!Song.Keep);
  var title=Ink.Title(14f);var small=Ink.Body(12f);float left=MissingColumns.Edge*k;
  Ink.DrawClipped(g,Song.Title,title,Theme.Text,left,Ink.Baseline(20*k,title),keepBox.Left-24*k-left);
  Ink.DrawClipped(g,note,small,Theme.Dim,left,Ink.Baseline(43*k,small),Width-left*2);
  var pattern=Ink.Number(12f,false);var number=Ink.Number(13f);var body=Ink.Body(12f);
  for(int i=0;i<Song.Lines.Count;i++)
  {
   var row=Song.Lines[i];float middle=(MissingColumns.TitleTall+i*MissingColumns.LineTall+MissingColumns.LineTall/2f)*k;
   Ink.Draw(g,new[]{new InkPart(row.Pattern,pattern,Theme.Text)},MissingColumns.All[0].X*k,Ink.Baseline(middle,pattern));
   Ink.Draw(g,new[]{new InkPart(row.Value,number,Theme.Text)},MissingColumns.All[1].X*k,Ink.Baseline(middle,number));
   Ink.DrawClipped(g,row.Source,body,Theme.Dim,MissingColumns.All[2].X*k,Ink.Baseline(middle,body),Width-left-MissingColumns.All[2].X*k);
  }
 }
 void Option(Graphics g,RectangleF box,string text,bool on)
 {
  float k=K,size=16*k;var ring=new RectangleF(box.Left,box.Top+(box.Height-size)/2,size,size);var font=Ink.Body(13f,on);
  var before=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
  using(var pen=new Pen(on?Theme.Accent:Theme.Dim,Math.Max(1f,1.5f*k)))g.DrawEllipse(pen,ring.Left+1,ring.Top+1,ring.Width-2,ring.Height-2);
  if(on){using var fill=new SolidBrush(Theme.Accent);float inset=size*.28f;g.FillEllipse(fill,ring.Left+inset,ring.Top+inset,size-inset*2,size-inset*2);}
  g.SmoothingMode=before;
  Ink.Draw(g,new[]{new InkPart(text,font,on?Theme.Text:Theme.Dim)},ring.Right+7*k,Ink.Baseline(box.Top+box.Height/2,font));
 }
 protected override void OnMouseDown(MouseEventArgs e)
 {
  base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;
  Focus();Place();
  if(keepBox.Contains(e.Location))Pick(true);else if(dropBox.Contains(e.Location))Pick(false);
 }
 protected override bool IsInputKey(Keys keyData)=>keyData is Keys.Left or Keys.Right||base.IsInputKey(keyData);
 protected override void OnKeyDown(KeyEventArgs e)
 {
  base.OnKeyDown(e);
  if(e.KeyCode==Keys.Left){Pick(true);e.Handled=true;}
  else if(e.KeyCode==Keys.Right){Pick(false);e.Handled=true;}
  else if(e.KeyCode==Keys.Space){Pick(!Song.Keep);e.Handled=true;}
 }
 protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
 protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
}

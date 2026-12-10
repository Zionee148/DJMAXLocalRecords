namespace LadderRecords;

// 단축키 설정 창.
// 다섯 동작과 리절트 등록·밴 점수표(v1.3.0)의 키(F1~F12, A~Z)와 Ctrl·Alt·Shift 를 고른다. 창 너비 460(100% 때의 값).
// 리절트 등록과 밴 점수표의 줄에만 '지정 안 함'이 있다. 그 기본 조합이 다른 동작이나 다른 프로그램과 겹쳐 지정하지 못했으면 '지정 안 함'으로 뜨고 아래에 까닭을 보인다(적용을 막지 않는다).
// 줄 번호가 곧 동작의 번호다: 0~4 다섯 동작, 5 리절트 등록, 6 밴 점수표(HotkeyTaken.Index 도 이 번호다).
// 화면에 놓는 순서는 기본 키 순서다(Order: F6 밴 점수표, F7 리절트 등록, F8~F12 다섯). 키를 바꿔도 순서는 그대로다.
// 표 아래에는 마우스를 올린 줄의 설명을 보인다. 마우스가 어느 줄에도 없으면 키보드로 옮겨 간 줄, 그것도 없으면 안내 한 줄(Explain).
// 설명 칸의 높이는 가장 긴 설명에 맞춰 둔다(마우스를 옮길 때 창이 들썩이지 않게).
// 같은 조합을 두 동작에 주면 그 줄들을 강조하고 무엇끼리 겹쳤는지 알린다(적용할 수 없다). 적용했는데 Windows 가 그 조합을 받아 주지 않으면(다른 프로그램이 쓰는 중)
// 창을 닫지 않고 그 동작과 조합을 알린다. 조합을 고치면 다시 적용할 수 있다. 취소·Esc·닫기는 고치던 것을 버린다.
// 아래쪽 '컬렉션 가져오기' 구역은 시작·중지 키의 읽기 전용 안내다(키는 ScanHotkeys 의 것을 적는다).
class HotkeyDialog:CompactDialog
{
 const int ContentWidth=422,NameWidth=148,KeyWidth=98,BoxWidth=58,RowHeight=37;   // 키 상자는 '지정 안 함'이 잘리지 않는 너비
 static int BoxLeft(int column)=>ContentWidth-BoxWidth*(3-column);
 readonly List<(Label Name,ComboBox Key,CheckBox Ctrl,CheckBox Alt,CheckBox Shift)> rows=new();
 readonly WordLabel problem=new("",ContentWidth,9.75f,"bad"){Visible=false,Margin=new(0,9,0,0)};   // 낱말 사이에서만 줄을 바꾼다
 readonly Button apply=new(){Text="적용",Tag="primary"};
 readonly Func<List<Hotkey>,Exception?>? commit;
 readonly Control collectionKeys;
 /// <summary>개발용 검사: '컬렉션 가져오기' 구역에 적힌 글(이름과 키)</summary>
 internal IReadOnlyList<string> CollectionKeyTexts=>collectionKeys.Controls.Cast<Control>().Select(c=>c.Text).ToList();
 int refused=-1;string refusedCombo="";   // Windows 가 받아 주지 않은 동작과 그때의 조합. 그 조합을 고칠 때까지 알림을 둔다
 internal const string Unassigned="지정 안 함";
 readonly WordLabel? resultNote,banNote;   // 리절트 등록·밴 점수표의 키를 지정하지 못한 까닭. 그 줄이 '지정 안 함'인 동안 보인다
 /// <summary>화면에 놓는 줄의 순서(동작 번호): 기본 키 순서 F6~F12</summary>
 internal static readonly int[] Order=[6,5,0,1,2,3,4];
 /// <summary>줄마다의 설명(동작 번호 순서)</summary>
 internal static readonly string[] Explains=[
  "마지막 노트가 끝나고 결과 화면으로 넘어가기 전, 플레이 화면에 최종 SCORE가 보일 때 누릅니다.",
  "곡 정보가 뜨지 않거나 틀릴 때 지금 곡을 처음부터 다시 감지합니다.",
  "저장 확인을 기다리는 동안 누르면 확인한 점수를 저장합니다.",
  "저장하지 않고 취소합니다. 점수를 확인하는 중에도 확인을 멈춥니다.",
  "게임 화면 감지를 시작합니다. 첫 곡을 시작하기 전에 누릅니다.",
  "리절트 화면이나 점수표에 본인 SCORE가 보일 때 누르면 그 점수를 읽어 등록합니다.",
  "밴 화면에서 누르면 다섯 곡의 하드·맥스 기록을 보여 줍니다. 다시 누르면 닫습니다. 감지 중일 때 작동합니다."];
 internal const string ExplainHint="줄에 마우스를 올리면 설명이 보입니다.";
 readonly WordLabel explain=new(ExplainHint,ContentWidth,9.75f,"dim");readonly Panel explainBox=new(){Margin=new(0,9,0,14)};
 int hovered=-1,reached=-1;bool opened;   // 마우스가 올라간 줄, 키보드 초점이 옮겨 간 줄(없으면 -1). 창이 뜰 때 처음 받는 초점은 옮겨 간 것으로 치지 않는다
 static uint Modifiers((Label Name,ComboBox Key,CheckBox Ctrl,CheckBox Alt,CheckBox Shift) r)=>(uint)((r.Ctrl.Checked?2:0)|(r.Alt.Checked?1:0)|(r.Shift.Checked?4:0));
 /// <summary>다섯 동작의 조합(리절트 등록은 ResultValue)</summary>
 public List<Hotkey> Value=>rows.Take(5).Select((r,i)=>new Hotkey(Hotkeys.Defaults()[i].Name,(Keys)r.Key.SelectedItem!,Modifiers(r))).ToList();
 /// <summary>리절트 등록의 조합. '지정 안 함'이면 null</summary>
 public Hotkey? ResultValue=>Optional(5,Hotkeys.ResultName);
 /// <summary>밴 점수표 열기·닫기의 조합. '지정 안 함'이면 null</summary>
 public Hotkey? BanValue=>Optional(6,Hotkeys.BanName);
 Hotkey? Optional(int row,string name)=>rows[row].Key.SelectedItem is Keys key?new Hotkey(name,key,Modifiers(rows[row])):null;
 // 줄마다 지금 고른 조합(지정 안 함이면 null)
 Hotkey?[] Chosen()=>Value.Cast<Hotkey?>().Append(ResultValue).Append(BanValue).ToArray();

 /// <param name="commit">적용을 누르면 불린다. 등록하고 저장한 뒤 null 을, 못 했으면 그 까닭을 돌려준다. 없으면 창만 닫는다</param>
 public HotkeyDialog(List<Hotkey> values,Func<List<Hotkey>,Exception?>? commit=null):this(values,commit,Hotkeys.ResultDefault(),null,Hotkeys.BanDefault(),null){}
 /// <param name="result">리절트 등록의 지금 조합. 지정하지 않았으면 null</param>
 /// <param name="resultOff">리절트 등록의 키를 지정하지 못한 까닭(Hotkeys.ResultOff). 사용자가 '지정 안 함'을 골랐거나 지정돼 있으면 null</param>
 /// <param name="ban">밴 점수표 열기·닫기의 지금 조합. 지정하지 않았으면 null</param>
 /// <param name="banOff">밴 점수표의 키를 지정하지 못한 까닭(Hotkeys.BanOff)</param>
 public HotkeyDialog(List<Hotkey> values,Func<List<Hotkey>,Exception?>? commit,Hotkey? result,string? resultOff,Hotkey? ban,string? banOff):base("단축키 설정")
 {
  this.commit=commit;Body.Padding=new(18,14,18,16);
  Body.Controls.Add(new SectionHeader("기록과 감지"){Width=ContentWidth,Margin=new(0,0,0,6)});
  var head=new Panel(){Size=new(ContentWidth,26),Margin=Padding.Empty,Tag="field"};
  void Head(string text,int left,int width,ContentAlignment align)=>head.Controls.Add(new Label(){Text=text,Tag="dim",AutoSize=false,Bounds=new(left,0,width,26),TextAlign=align,Font=Theme.Px(AppFonts.Ui,9f,FontStyle.Bold),BackColor=Color.Transparent});
  Head("동작",8,NameWidth-8,ContentAlignment.MiddleLeft);Head("키",NameWidth+2,KeyWidth,ContentAlignment.MiddleLeft);
  Head("Ctrl",BoxLeft(0),BoxWidth,ContentAlignment.MiddleCenter);Head("Alt",BoxLeft(1),BoxWidth,ContentAlignment.MiddleCenter);Head("Shift",BoxLeft(2),BoxWidth,ContentAlignment.MiddleCenter);
  Body.Controls.Add(head);
  // 한 줄. optional 이면 키 목록의 처음에 '지정 안 함'이 있다(item 이 null 이면 그것을 고른 채로 뜨고, 보조 키는 기본 조합의 것으로 둔다)
  Panel AddRow(string label,Hotkey? item,Hotkey usual,bool optional)
  {
   int index=rows.Count;uint modifiers=(item??usual).Modifiers;
   var row=new Panel(){Size=new(ContentWidth,RowHeight),Margin=Padding.Empty};
   var name=new Label(){Text=label,AutoSize=false,Bounds=new(8,0,NameWidth-8,RowHeight-1),TextAlign=ContentAlignment.MiddleLeft,Font=Theme.Px(AppFonts.Ui,9.75f,FontStyle.Bold),UseMnemonic=false};
   var key=new ThemedCombo(){DropDownStyle=ComboBoxStyle.DropDownList,Width=KeyWidth,AccessibleName=label+" 키"};
   if(optional)key.Items.Add(Unassigned);
   key.Items.AddRange(Enumerable.Range((int)Keys.F1,12).Select(k=>(object)(Keys)k).Concat(Enumerable.Range((int)Keys.A,26).Select(k=>(object)(Keys)k)).ToArray());key.SelectedItem=item==null?Unassigned:item.Key;
   key.Location=new(NameWidth,(RowHeight-1-key.PreferredHeight)/2);
   CheckBox Box(string modifier,uint bit,int column)=>new(){Text="",AutoSize=false,Size=new(18,18),Location=new(BoxLeft(column)+(BoxWidth-18)/2+2,(RowHeight-1-18)/2),Checked=(modifiers&bit)!=0,AccessibleName=label+" "+modifier};
   var ctrl=Box("Ctrl",2,0);var alt=Box("Alt",1,1);var shift=Box("Shift",4,2);
   var line=new Panel(){Bounds=new(0,RowHeight-1,ContentWidth,1),Tag="line"};
   row.Controls.AddRange(new Control[]{name,key,ctrl,alt,shift,line});
   rows.Add((name,key,ctrl,alt,shift));
   key.SelectedIndexChanged+=(_,_)=>Review();ctrl.CheckedChanged+=(_,_)=>Review();alt.CheckedChanged+=(_,_)=>Review();shift.CheckedChanged+=(_,_)=>Review();
   // 설명: 마우스가 줄 안(어느 부품 위든)에 있으면 이 줄. 키 상자나 체크 상자로 키보드 초점이 옮겨 오면 이 줄이 옮겨 간 줄이다
   foreach(var part in row.Controls.Cast<Control>().Append(row)){part.MouseEnter+=(_,_)=>Hover(index,row,true);part.MouseLeave+=(_,_)=>Hover(index,row,false);}
   foreach(var part in new Control[]{key,ctrl,alt,shift}){part.Enter+=(_,_)=>Reach(index,true);part.Leave+=(_,_)=>Reach(index,false);}
   return row;
  }
  var placed=values.Take(5).Select(item=>AddRow(item.Name,item,item,false)).ToList();
  placed.Add(AddRow(Hotkeys.ResultName,result,Hotkeys.ResultDefault(),true));
  placed.Add(AddRow(Hotkeys.BanName,ban,Hotkeys.BanDefault(),true));
  foreach(int i in Order)Body.Controls.Add(placed[i]);
  if(result==null&&resultOff!=null)Body.Controls.Add(resultNote=new WordLabel(resultOff,ContentWidth,9.75f,"bad"){Margin=new(0,9,0,0)});
  if(ban==null&&banOff!=null)Body.Controls.Add(banNote=new WordLabel(banOff,ContentWidth,9.75f,"bad"){Margin=new(0,9,0,0)});
  Body.Controls.Add(problem);
  explainBox.Controls.Add(explain);FitExplain();Body.Controls.Add(explainBox);
  Load+=(_,_)=>FitExplain();   // 크기 단계만큼 키운 뒤의 글꼴로 다시 잰다
  // 컬렉션 가져오기의 두 키(읽기 전용 안내. 바꿀 수 없다)
  Body.Controls.Add(new SectionHeader("컬렉션 가져오기"){Width=ContentWidth,Margin=new(0,0,0,6)});
  collectionKeys=KeyBoxes.Make(0,ContentWidth,ScanHotkeys.Start,ScanHotkeys.Stop);collectionKeys.Margin=new(0,0,0,14);Body.Controls.Add(collectionKeys);
  Body.Controls.Add(new Panel(){Size=new(ContentWidth,1),Margin=new(0,0,0,12),Tag="line"});
  var cancel=new Button(){Text="취소",DialogResult=DialogResult.Cancel};
  Body.Controls.Add(Parts.Footer(ContentWidth,apply,cancel));
  apply.Click+=(_,_)=>Apply();AcceptButton=apply;CancelButton=cancel;
  Review();
 }
 protected override void OnShown(EventArgs e){base.OnShown(e);opened=true;}
 void Hover(int index,Control row,bool enter)
 {
  if(enter)hovered=index;
  else if(hovered==index&&!row.ClientRectangle.Contains(row.PointToClient(Cursor.Position)))hovered=-1;   // 줄 안의 다른 부품으로 옮겨 간 것은 줄을 떠난 것이 아니다
  else return;
  Explain();
 }
 void Reach(int index,bool enter)
 {
  if(enter){if(!opened)return;reached=index;}
  else if(reached==index)reached=-1;
  else return;
  Explain();
 }
 /// <summary>표 아래의 설명을 지금 줄에 맞춘다</summary>
 void Explain()
 {
  int at=hovered>=0?hovered:reached;
  string text=at>=0?Explains[at]:ExplainHint,tone=at>=0?"":"dim";
  if(explain.Text!=text)explain.Text=text;if(explain.Tone!=tone)explain.Tone=tone;
 }
 // 설명 칸의 높이: 가장 긴 설명에 맞춘다
 void FitExplain()
 {
  string kept=explain.Text;int most=0;
  foreach(string text in Explains.Append(ExplainHint)){explain.Text=text;most=Math.Max(most,explain.Height);}
  explain.Text=kept;explainBox.Size=new(explain.Width,most);
 }
 /// <summary>개발용 검사: 그 줄(동작 번호)에 마우스를 올린 것과 같게 설명을 보인다</summary>
 internal void ExplainRow(int index){hovered=index;Explain();}
 /// <summary>개발용 검사: 지금 보이는 설명</summary>
 internal string ExplainText=>explain.Text;
 void Mark(int index,bool wrong){rows[index].Name.Tag=wrong?"bad":null;rows[index].Name.ForeColor=Theme.For(rows[index].Name);}
 // 지금 고른 조합을 본다: 같은 조합이 둘 이상이면 그 줄들을 강조하고 적용을 막는다
 void Review()
 {
  var chosen=Chosen();   // 리절트 등록(5)과 밴 점수표(6)는 지정했을 때만 겹침을 본다
  for(int i=5;i<rows.Count;i++)rows[i].Ctrl.Enabled=rows[i].Alt.Enabled=rows[i].Shift.Enabled=chosen[i]!=null;
  if(resultNote!=null)resultNote.Visible=chosen[5]==null;if(banNote!=null)banNote.Visible=chosen[6]==null;
  if(refused>=0&&(chosen[refused] is not {} kept||Hotkeys.Format(kept)!=refusedCombo))refused=-1;
  var same=chosen.Select((k,i)=>(Key:k,Index:i)).Where(x=>x.Key!=null).GroupBy(x=>(x.Key!.Key,x.Key.Modifiers)).Where(g=>g.Count()>1).ToList();
  var marked=same.SelectMany(g=>g.Select(x=>x.Index)).ToHashSet();if(refused>=0)marked.Add(refused);
  for(int i=0;i<rows.Count;i++)Mark(i,marked.Contains(i));
  string? text=same.Count>0
   ?string.Join("\n",same.Select(g=>$"{string.Join("·",g.Select(x=>$"‘{x.Key!.Name}’"))}에 같은 단축키({Hotkeys.Format(g.First().Key!)})가 지정되어 있습니다. 다른 조합을 선택해 주세요."))
   :refused>=0?$"‘{chosen[refused]!.Name}’에 지정한 {refusedCombo}{Josa(refusedCombo)} 다른 프로그램이 사용 중입니다. 다른 조합을 선택해 주세요.":null;
  problem.Text=text??"";problem.Visible=text!=null;apply.Enabled=text==null;
 }
 // 조합의 끝 글자(키 이름)에 맞는 목적격 조사. F1~F12 는 숫자를 읽은 소리, A~Z 는 글자 이름의 소리로 고른다
 static string Josa(string combo)
 {
  string key=combo[(combo.LastIndexOf('+')+1)..];
  bool closed=key.Length>1&&key[0]=='F'?key[^1] is '0' or '1' or '3' or '6' or '7' or '8':key is "L" or "M" or "N" or "R";
  return closed?"을":"를";
 }
 void Apply()
 {
  if(!apply.Enabled)return;
  var value=Value;var error=commit?.Invoke(value);
  if(error==null){DialogResult=DialogResult.OK;return;}
  if(error is HotkeyTaken taken&&taken.Index<rows.Count&&Chosen()[taken.Index] is {} wanted){refused=taken.Index;refusedCombo=Hotkeys.Format(wanted);Review();return;}
  problem.Text=error.Message;problem.Visible=true;   // 그 밖의 까닭(저장 실패 등)은 그대로 보인다. 조합을 바꾸지 않고 다시 적용할 수 있다
 }
}

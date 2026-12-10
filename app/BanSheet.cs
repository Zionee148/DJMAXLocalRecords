using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
namespace LadderRecords;

/// <summary>밴 점수표의 한 칸. Hard·Max: 그 판정의 최고 SCORE(기록이 없으면 null: '—'). Failed: 그 후보를 읽지 못했다('인식 실패').
/// HardDay·MaxDay: 그 최고 기록을 낸 날(이 PC 의 시간대). 기록은 있는데 시각이 없으면 null('날짜 미상')</summary>
readonly record struct BanCell(int? Hard,int? Max,bool Failed=false,DateOnly? HardDay=null,DateOnly? MaxDay=null)
{
 /// <summary>두 판정의 최고 기록(RecordStore.Best)으로 만든다. 같은 점수를 여러 번 냈으면 Best 가 고른 판, 곧 마지막으로 낸 판의 날이다</summary>
 public static BanCell Of(Play? hard,Play? max)=>new(hard?.Score,max?.Score,false,Day(hard),Day(max));
 static DateOnly? Day(Play? play)=>play?.At is {} at?DateOnly.FromDateTime(at.ToLocalTime()):null;
}

// 밴 점수표의 그림(v1.3.0). 자리는 1920×1080 게임 화면 기준이다.
// 후보 다섯의 재킷(왼쪽 230·550·870·1190·1510, 너비 180, 위 410~590) 바로 오른쪽 10 에 너비 121·높이 96 의 판을 재킷 높이의 가운데(452~548)에 둔다.
// 재킷과 그 아래의 버튼·패턴 띠(590~621)는 가리지 않는다: 점수표가 떠 있는 동안에도 판독이 그 자리를 보고, 화면 복사에는 이 창도 함께 찍힌다.
// 판 안: 안쪽 여백 4, 줄 높이 40 둘(사이 8). 줄의 왼쪽에 30×40 꼬리표('하드' 빨강, '맥스' 보라), 오른쪽 끝(판 오른쪽에서 9)에 숫자와 그 아래 기록을 낸 날(yyyy-MM-dd)을 맞춘다.
// 기록이 없으면 '—' 만 줄 가운데에, 시각이 없는 기록은 날짜 자리에 '날짜 미상'.
// 치수와 색은 OBS 용 페이지(ban.html)와 같게 둔다. 고치면 둘 다 고친다.
static class BanSheetArt
{
 public const int Slots=5,Left=420,Step=320,Top=452,PanelWidth=121,PanelHeight=96,Width=Step*(Slots-1)+PanelWidth;
 const int Pad=4,RowHeight=40,RowGap=8,TagWidth=30,NumberHeight=24,DayTop=24,DayHeight=12;
 public const string HardName="하드",MaxName="맥스",FailedText="인식 실패",NoRecord="—",NoDay="날짜 미상";
 static readonly Color Panel=Color.FromArgb(225,10,12,18),Hard=Color.FromArgb(183,12,66),Max=Color.FromArgb(194,17,201),Missing=Color.FromArgb(140,146,158),Unread=Color.FromArgb(200,204,212),DayColor=Color.FromArgb(150,156,168);
 /// <summary>날짜 줄의 글자(창과 /ban-state 가 같이 쓴다). 시각이 없으면 null</summary>
 public static string? DayText(DateOnly? day)=>day?.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);

 /// <summary>게임 화면(화면 좌표)에서 점수표의 띠가 놓일 자리</summary>
 public static Rectangle Place(Rectangle game)
 {
  double scale=game.Width/1920.0;
  return new(game.Left+(int)Math.Round(Left*scale),game.Top+(int)Math.Round(Top*scale),Math.Max(1,(int)Math.Round(Width*scale)),Math.Max(1,(int)Math.Round(PanelHeight*scale)));
 }
 /// <summary>다섯 칸을 그린 그림(미리 곱한 알파. 판 밖은 투명). 비어 있는 칸(null)은 그리지 않는다</summary>
 public static Bitmap Draw(IReadOnlyList<BanCell?> cells,Size size)
 {
  var image=new Bitmap(Math.Max(1,size.Width),Math.Max(1,size.Height),PixelFormat.Format32bppPArgb);
  using var g=Graphics.FromImage(image);
  g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAlias;g.PixelOffsetMode=PixelOffsetMode.Half;
  g.ScaleTransform(image.Width/(float)Width,image.Height/(float)PanelHeight);
  using var number=new Font(AppFonts.LatinMedium,18f,FontStyle.Regular,GraphicsUnit.Pixel);
  using var tag=new Font(AppFonts.Ui,12f,FontStyle.Bold,GraphicsUnit.Pixel);
  using var note=new Font(AppFonts.UiMedium,14f,FontStyle.Regular,GraphicsUnit.Pixel);
  using var dayFont=new Font(AppFonts.LatinMedium,12f,FontStyle.Regular,GraphicsUnit.Pixel);
  using var noDayFont=new Font(AppFonts.UiMedium,11f,FontStyle.Regular,GraphicsUnit.Pixel);
  using var middle=new StringFormat(StringFormat.GenericTypographic){Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip};
  using var right=new StringFormat(StringFormat.GenericTypographic){Alignment=StringAlignment.Far,LineAlignment=StringAlignment.Center,FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip};
  using var panel=new SolidBrush(Panel);using var white=new SolidBrush(Color.White);using var missing=new SolidBrush(Missing);using var unread=new SolidBrush(Unread);using var dayBrush=new SolidBrush(DayColor);
  for(int slot=0;slot<Slots&&slot<cells.Count;slot++)
  {
   if(cells[slot] is not {} cell)continue;
   float x=slot*Step;
   using(var back=BadgeDesign.Rounded(new RectangleF(x,0,PanelWidth,PanelHeight),5))g.FillPath(panel,back);
   if(cell.Failed){g.DrawString(FailedText,note,unread,new RectangleF(x,0,PanelWidth,PanelHeight),middle);continue;}
   for(int row=0;row<2;row++)
   {
    float y=Pad+row*(RowHeight+RowGap),textLeft=x+Pad+TagWidth,textWidth=PanelWidth-Pad-5-Pad-TagWidth;int? value=row==0?cell.Hard:cell.Max;
    using(var brush=new SolidBrush(row==0?Hard:Max))using(var shape=BadgeDesign.Rounded(new RectangleF(x+Pad,y,TagWidth,RowHeight),3))g.FillPath(brush,shape);
    g.DrawString(row==0?HardName:MaxName,tag,white,new RectangleF(x+Pad,y,TagWidth,RowHeight),middle);
    if(value==null){g.DrawString(NoRecord,number,missing,new RectangleF(textLeft,y+1,textWidth,RowHeight),right);continue;}
    g.DrawString(value.Value.ToString(),number,white,new RectangleF(textLeft,y+1,textWidth,NumberHeight),right);
    var day=DayText(row==0?cell.HardDay:cell.MaxDay);
    g.DrawString(day??NoDay,day==null?noDayFont:dayFont,dayBrush,new RectangleF(textLeft,y+DayTop,textWidth,DayHeight),right);
   }
  }
  return image;
 }
}

// 밴 점수표의 창: 게임 창 위에 뜨는 투명 창. 클릭이 통과하고(WS_EX_TRANSPARENT) 포커스를 받지 않으며(WS_EX_NOACTIVATE) 작업 표시줄과 Alt+Tab 에 없다(WS_EX_TOOLWINDOW).
// 그림은 알파까지 통째로 넘긴다(UpdateLayeredWindow). 자리와 크기도 그때 함께 정한다.
// 그릴 때마다 최상위 창들의 맨 위로 다시 올린다(게임 창이 뒤에 최상위로 올라와도 그 아래에 남지 않게).
// 그래도 독점 전체화면의 게임 위에는 보이지 않을 수 있다. 그 환경에서는 OBS 용 페이지를 쓴다.
sealed class BanSheet:Form
{
 [StructLayout(LayoutKind.Sequential)]struct Spot{public int X,Y;}
 [StructLayout(LayoutKind.Sequential)]struct Extent{public int Width,Height;}
 [StructLayout(LayoutKind.Sequential,Pack=1)]struct Blend{public byte Op,Flags,Alpha,Format;}
 [DllImport("user32.dll",SetLastError=true)]static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Spot place,ref Extent size,IntPtr source,ref Spot from,int key,ref Blend blend,int flags);
 [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
 [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
 [DllImport("gdi32.dll")]static extern IntPtr SelectObject(IntPtr dc,IntPtr item);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr item);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr window,int command);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,int flags);
 const int Layered=0x80000,ClickThrough=0x20,ToolWindow=0x80,Topmost=0x8,NoActivate=0x08000000;

 public BanSheet(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;Text="밴 화면 하드·맥스";}
 protected override bool ShowWithoutActivation=>true;
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=Layered|ClickThrough|ToolWindow|Topmost|NoActivate;return p;}}
 /// <summary>지금 보이는 자리(화면 좌표). 보이지 않으면 null</summary>
 public Rectangle? ShownAt{get;private set;}
 /// <summary>지금 보이는 칸들(개발용 검사가 읽는다)</summary>
 public IReadOnlyList<BanCell?> Cells{get;private set;}=Array.Empty<BanCell?>();

 /// <summary>게임 화면(화면 좌표)의 재킷 옆에 다섯 칸을 보인다. 포커스는 옮기지 않는다</summary>
 public void Present(Rectangle game,IReadOnlyList<BanCell?> cells)
 {
  var place=BanSheetArt.Place(game);
  using var image=BanSheetArt.Draw(cells,place.Size);
  IntPtr screen=GetDC(IntPtr.Zero),memory=CreateCompatibleDC(screen),bitmap=image.GetHbitmap(Color.FromArgb(0)),old=SelectObject(memory,bitmap);
  try
  {
   var at=new Spot{X=place.Left,Y=place.Top};var size=new Extent{Width=image.Width,Height=image.Height};var from=new Spot();
   var blend=new Blend{Op=0,Flags=0,Alpha=255,Format=1};   // AC_SRC_OVER, 화소마다의 알파(AC_SRC_ALPHA)
   UpdateLayeredWindow(Handle,screen,ref at,ref size,memory,ref from,0,ref blend,2);   // ULW_ALPHA
  }
  finally{SelectObject(memory,old);DeleteObject(bitmap);DeleteDC(memory);ReleaseDC(IntPtr.Zero,screen);}
  SetWindowPos(Handle,(IntPtr)(-1),0,0,0,0,0x53);   // HWND_TOPMOST 의 맨 위로, 보이게. SWP_NOSIZE|SWP_NOMOVE|SWP_NOACTIVATE|SWP_SHOWWINDOW(자리·크기는 위에서 정했고 포커스는 옮기지 않는다)
  ShownAt=place;Cells=cells.ToArray();
 }
 public void Conceal(){if(ShownAt==null)return;ShowWindow(Handle,0);ShownAt=null;Cells=Array.Empty<BanCell?>();}
}

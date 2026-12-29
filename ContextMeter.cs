using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using System.Windows.Forms;
using System.Threading;
class Meter : Form {
 const string lib="winsqlite3.dll";
 static readonly string home=Path.GetFullPath(Environment.GetEnvironmentVariable("CODEX_HOME") ??
     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"))+Path.DirectorySeparatorChar;
 [DllImport(lib,CharSet=CharSet.Ansi)] static extern int sqlite3_open_v2(byte[] f,out IntPtr db,int flags,IntPtr vfs);
 [DllImport(lib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_prepare16_v2(IntPtr db,string q,int n,out IntPtr stmt,IntPtr tail);
 [DllImport(lib)] static extern int sqlite3_step(IntPtr st);
 [DllImport(lib)] static extern IntPtr sqlite3_column_text16(IntPtr st,int i);
 [DllImport(lib)] static extern int sqlite3_finalize(IntPtr st);
 [DllImport(lib)] static extern int sqlite3_close(IntPtr db);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
 [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
 [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr w);
 [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
 static string Query(string file,string sql){
  IntPtr db=IntPtr.Zero,st=IntPtr.Zero;
  try{
   if(sqlite3_open_v2(Encoding.UTF8.GetBytes(home+file+"\0"),out db,1,IntPtr.Zero)!=0)return null;
   if(sqlite3_prepare16_v2(db,sql,-1,out st,IntPtr.Zero)!=0||sqlite3_step(st)!=100)return null;
   return Marshal.PtrToStringUni(sqlite3_column_text16(st,0));
  }finally{if(st!=IntPtr.Zero)sqlite3_finalize(st);if(db!=IntPtr.Zero)sqlite3_close(db);}
 }
 static string Route(){
  string r=Query(".codex-global-state.sqlite","select value from settings where key='desktop-last-route-v1' limit 1");
  return Regex.Match(r??"","/local/([0-9a-f-]{36})").Groups[1].Value;
 }
 static string PathFor(string id){
  if(!Regex.IsMatch(id,"^[0-9a-f-]{36}$"))return null;
  var p=Query("state_5.sqlite","select rollout_path from threads where id='"+id+"'");
  if(p!=null && File.Exists(p.Replace(@"\\?\", "")))return p.Replace(@"\\?\", "");
  foreach(var f in Directory.EnumerateFiles(home+"sessions","*"+id+".jsonl",SearchOption.AllDirectories))return f;
  return null;
 }
 static readonly Regex usage=new Regex(@"""last_token_usage""\s*:\s*\{[^}]*?""total_tokens""\s*:\s*(\d+)\s*[^}]*\}[^{}]*?""model_context_window""\s*:\s*(\d+)",RegexOptions.Compiled);
 string thread="",file; long size=-1,used,cap; string latest="";
 void Read(string id){
  if(id!=thread){thread=id;size=-1;used=cap=0;file=null;latest="";}
  if(file==null||!File.Exists(file))file=PathFor(id);
  if(file==null)return;
  using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
   long len=f.Length;if(len==size)return;
   for(int n=65536;n<=16777216;n*=4){
    f.Position=Math.Max(0,len-n);
    string s;using(var r=new StreamReader(f,Encoding.UTF8,false,8192,true))s=r.ReadToEnd();
    var matches=usage.Matches(s);
    if(matches.Count>0){
     var m=matches[matches.Count-1];
     long a=long.Parse(m.Groups[1].Value),b=long.Parse(m.Groups[2].Value);
     int start=s.LastIndexOf('\n',m.Index)+1;
     if(!s.Substring(start,m.Index-start).Contains("\"token_count\""))break;
     used=a;cap=b;size=len;
     var tm=Regex.Match(s.Substring(start,Math.Min(100,s.Length-start)),@"\d{4}-\d\d-\d\dT[\d:.]+Z");
     DateTime t;if(DateTime.TryParse(tm.Value,out t)) latest=t.ToLocalTime().ToString("HH:mm:ss");
     return;
    }
    if(len<=n)break;
   }
  }
 }
 static System.Windows.Rect LocateShare(IntPtr w,System.Windows.Rect bounds){
  var root=AutomationElement.FromHandle(w);
  var names=new OrCondition(new PropertyCondition(AutomationElement.NameProperty,"分享"),
                            new PropertyCondition(AutomationElement.NameProperty,"共享"),
                            new PropertyCondition(AutomationElement.NameProperty,"Share"));
  var match=new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),names);
  var best=System.Windows.Rect.Empty;
  foreach(AutomationElement el in root.FindAll(TreeScope.Descendants,match)){
   var b=el.Current.BoundingRectangle;
   if(!b.IsEmpty && b.Width>0 && b.Height>0 && !el.Current.IsOffscreen &&
      b.Left>bounds.Left+bounds.Width/2 && b.Top>=bounds.Top && b.Top<bounds.Top+bounds.Height/3 &&
      (best.IsEmpty || b.Top<best.Top))best=b;
  }
  return best;
 }
 Point BesideShare(System.Windows.Rect bounds,System.Windows.Rect share,int width,int height){
  // Leave the title bar and the Share hit area accessible, including when expanded.
  double right=share.IsEmpty?bounds.Right-S(112):share.Left-S(8);
  double center=share.IsEmpty?bounds.Top+S(59):share.Top+share.Height/2;
  double x=right-width,y=Math.Max(bounds.Top+S(36),center-height/2.0);
  if(x<bounds.Left+S(4)){
   x=Math.Max(bounds.Left+S(4),bounds.Right-width-S(8));
   y=share.IsEmpty?bounds.Top+S(82):share.Bottom+S(8);
  }
  return new Point((int)Math.Round(x),(int)Math.Round(y));
 }
 float scale=1; bool mini=false,expanded=false; string last="";
 readonly ToolTip tip=new ToolTip();
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08080080;return p;}}
 int S(double n){return (int)Math.Round(scale*n);}
 string Pct(){return cap==0?"—":(100.0*used/cap).ToString("0.0")+"%";}
 static string K(long n){return (n/1000.0).ToString("0.#")+"k";}
 static GraphicsPath Box(RectangleF r,float radius){
  var p=new GraphicsPath();float d=radius*2;
  p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 void Label(Graphics g,string value,float x,float y,float pts,Color c,bool bold){
  using(var font=new Font("Microsoft YaHei UI",pts*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
  using(var b=new SolidBrush(c)){
   if(transparency>=45){
    using(var shade=new SolidBrush(Color.FromArgb(200,16,24,32))){
     float offset=Math.Max(1,scale*0.8f);
     for(int dx=-1;dx<=1;dx++)for(int dy=-1;dy<=1;dy++)
      if(dx!=0||dy!=0)g.DrawString(value,font,shade,x*scale+offset*dx,y*scale+offset*dy,StringFormat.GenericTypographic);
    }
   }
   g.DrawString(value,font,b,x*scale,y*scale,StringFormat.GenericTypographic);
  }
 }
 int transparency=100;
 [StructLayout(LayoutKind.Sequential)]
 struct BitmapHeader {
  public int size,width,height;
  public short planes,bits;
  public int compression,bytes,xppm,yppm,colors,important;
 }
 [StructLayout(LayoutKind.Sequential,Pack=1)]
 struct Blend { public byte op,flags,alpha,format; }
 [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapHeader info,uint usage,out IntPtr pixels,IntPtr section,uint offset);
 [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
 [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
 [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
 [DllImport("user32.dll",SetLastError=true)]
 static extern bool UpdateLayeredWindow(IntPtr hwnd,IntPtr screen,IntPtr dest,ref Size size,
    IntPtr dc,ref Point source,uint key,ref Blend blend,uint flags);
 // Keep alpha per pixel. Form.Opacity would also fade the text and ring.
 void Present(){
  if(!IsHandleCreated||IsDisposed||Width<1||Height<1)return;
  IntPtr dc=CreateCompatibleDC(IntPtr.Zero),dib=IntPtr.Zero,old=IntPtr.Zero,pixels;
  if(dc==IntPtr.Zero)return;
  try{
   var header=new BitmapHeader{size=40,width=Width,height=-Height,planes=1,bits=32};
   dib=CreateDIBSection(dc,ref header,0,out pixels,IntPtr.Zero,0);
   if(dib==IntPtr.Zero)return;
   using(var image=new Bitmap(Width,Height,Width*4,System.Drawing.Imaging.PixelFormat.Format32bppPArgb,pixels))
   using(var g=Graphics.FromImage(image))DrawMeter(g);
   old=SelectObject(dc,dib);
   Size frame=Size;Point source=Point.Empty;
   var blend=new Blend{alpha=255,format=1};
   if(!UpdateLayeredWindow(Handle,IntPtr.Zero,IntPtr.Zero,ref frame,dc,ref source,0,ref blend,2))
    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
  }finally{
   if(old!=IntPtr.Zero)SelectObject(dc,old);
   if(dib!=IntPtr.Zero)DeleteObject(dib);
   DeleteDC(dc);
  }
 }
 void DrawMeter(Graphics g){
  g.Clear(Color.Transparent);
  g.SmoothingMode=SmoothingMode.AntiAlias;
  // Alpha 1 at the transparent endpoint preserves drag and context-menu hit testing.
  int alpha=Math.Max(1,(int)Math.Round(255*(100-transparency)/100.0));
  using(var bg=new SolidBrush(Color.FromArgb(alpha,BackColor)))
  using(var shape=Box(new RectangleF(0,0,Width,Height),Math.Min(S(14),Math.Min(Width,Height)/4)))
   g.FillPath(bg,shape);
  g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
  // Fit the content uniformly inside the resized frame to keep the dial round.
  float zoom=Math.Min(Width/(BaseWidth*scale),Height/(BaseHeight*scale));
  g.TranslateTransform((Width-BaseWidth*scale*zoom)/2,(Height-BaseHeight*scale*zoom)/2);
  g.ScaleTransform(zoom,zoom);
  double ratio=cap==0?0:Math.Min(1,(double)used/cap);
  Color accent=ColorTranslator.FromHtml(ratio>=.9?"#FF957E":ratio>=.7?"#FFCB76":"#61E2BA");
  var muted=Color.FromArgb(184,199,209);
  var box=new RectangleF(12*scale,13*scale,36*scale,36*scale);
  using(var track=new Pen(Color.FromArgb(62,79,88),4*scale))g.DrawEllipse(track,box);
  using(var pen=new Pen(accent,4*scale)){pen.StartCap=pen.EndCap=LineCap.Round;if(ratio>0)g.DrawArc(pen,box,-90,(float)(360*ratio));}
  if(mini){Label(g,cap==0?" —":Math.Round(100*ratio)+"%",18,23,11,accent,true);return;}
  Label(g,"上下文",59,9,12,muted,false);Label(g,Pct(),111,7,15,accent,true);
  Label(g,cap==0?"等待用量数据":K(used)+" / "+K(cap),59,29,14,Color.White,true);
  if(expanded){
   Label(g,"已用  "+used.ToString("N0"),14,62,12,Color.White,false);
   Label(g,"剩余  "+Math.Max(0,cap-used).ToString("N0"),14,82,12,Color.White,false);
   Label(g,"最近请求  "+latest,14,103,11,muted,false);
  }
 }
 bool compact=false;
 // Use physical desktop coordinates so a pinned position also works on monitors left of the primary.
 readonly string positionFile;
 Point? pinned;
 Point down,origin;
 bool pressed,dragging;
 int BaseWidth {get{return mini?60:177;}}
 int BaseHeight {get{return expanded&&!mini?130:62;}}
 int wide=100,tall=100,startWide,startTall,edge;
 Size initial;
 const int LeftEdge=1,RightEdge=2,TopEdge=4,BottomEdge=8;
 static int Limit(double value){return Math.Max(65,Math.Min(300,(int)Math.Round(value)));}
 int Hit(Point p){
  int grip=Math.Min(S(7),Math.Min(Width,Height)/6);
  int corner=Math.Min(S(15),Math.Min(Width,Height)/4);
  bool side=p.X<corner||p.X>=Width-corner;
  bool end=p.Y<corner||p.Y>=Height-corner;
  int n=side&&end?corner:grip;
  return (p.X<n?LeftEdge:p.X>=Width-n?RightEdge:0) |
         (p.Y<n?TopEdge:p.Y>=Height-n?BottomEdge:0);
 }
 static Cursor Pointer(int h){
  if(h==0)return Cursors.Hand;
  if(h<=2)return Cursors.SizeWE;
  if(h==4||h==8)return Cursors.SizeNS;
  return h==5||h==10?Cursors.SizeNWSE:Cursors.SizeNESW;
 }
 void ResizeFrame(int w,int h){
  if(Width==w && Height==h)return;
  Size=new Size(w,h);
  Present();
 }
 void ResizeDrag(int dx,int dy){
  bool horizontal=(edge&3)!=0,vertical=(edge&12)!=0;
  double fx=1.0+((edge&LeftEdge)!=0?-dx:dx)/(double)initial.Width;
  double fy=1.0+((edge&TopEdge)!=0?-dy:dy)/(double)initial.Height;
  if(horizontal&&vertical){
   double factor=Math.Abs(fx-1)>Math.Abs(fy-1)?fx:fy;
   fx=fy=Math.Max(65.0/Math.Min(startWide,startTall),
                  Math.Min(300.0/Math.Max(startWide,startTall),factor));
  }
  wide=horizontal?Limit(startWide*fx):startWide;
  tall=vertical?Limit(startTall*fy):startTall;
  ResizeFrame(S(BaseWidth*wide/100.0),S(BaseHeight*tall/100.0));
  Location=new Point(origin.X+((edge&LeftEdge)!=0?initial.Width-Width:0),
                     origin.Y+((edge&TopEdge)!=0?initial.Height-Height:0));
 }
 ToolStripMenuItem small;
 static Point Fit(Point p,Size size,Rectangle area){
  return new Point(Math.Max(area.Left,Math.Min(p.X,area.Right-size.Width)),
                   Math.Max(area.Top,Math.Min(p.Y,area.Bottom-size.Height)));
 }
 void LoadPosition(){
  try{
   var fields=File.ReadAllText(positionFile).Trim().Split(',');
   int x,y;
   if(fields.Length>=2 && int.TryParse(fields[0],out x) && int.TryParse(fields[1],out y))
    pinned=new Point(x,y);
   int w,h;
   if(fields.Length>=4 && int.TryParse(fields[2],out w) && int.TryParse(fields[3],out h)){
    wide=Limit(w);tall=Limit(h);
   }
   int t;if(fields.Length>=5 && int.TryParse(fields[4],out t))transparency=Math.Max(0,Math.Min(100,t));
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 void SavePosition(){
  try{
   if(!pinned.HasValue && wide==100 && tall==100 && transparency==100){File.Delete(positionFile);return;}
   string coords=pinned.HasValue?pinned.Value.X+","+pinned.Value.Y:",";
   File.WriteAllText(positionFile,coords+","+wide+","+tall+","+transparency);
  }catch(Exception ex){MessageBox.Show("无法保存位置："+ex.Message);}
 }
 void BeginDrag(Point cursor){
  pressed=true;dragging=false;down=cursor;origin=Location;tip.Hide(this);
  initial=Size;startWide=wide;startTall=tall;
  edge=Hit(new Point(cursor.X-Left,cursor.Y-Top));
 }
 void MoveDrag(Point cursor){
  if(!pressed)return;
  int dx=cursor.X-down.X,dy=cursor.Y-down.Y;
  if(!dragging && Math.Abs(dx)<S(4) && Math.Abs(dy)<S(4))return;
  dragging=true;
  if(edge!=0){Cursor=Pointer(edge);ResizeDrag(dx,dy);return;}
  Cursor=Cursors.SizeAll;
  Location=new Point(origin.X+dx,origin.Y+dy);
 }
 void FinishDrag(Point cursor){
  if(!pressed)return;
  MoveDrag(cursor);pressed=false;Cursor=Cursors.Hand;
  if(dragging){
   pinned=Location=Fit(Location,Size,Screen.FromPoint(cursor).WorkingArea);
   SavePosition();
  }else{
   small.Checked=false;compact=false;expanded=!expanded;
  }
  dragging=false;
 }
 protected override void WndProc(ref Message m){
  // MA_NOACTIVATE keeps keyboard focus in the chat while allowing mouse input.
  if(m.Msg==0x21){m.Result=(IntPtr)3;return;}
  base.WndProc(ref m);
 }
 public Meter(string settings=null){
  positionFile=settings??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"position.txt");
  LoadPosition();
  Text="Codex 上下文用量";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
  DoubleBuffered=true;BackColor=Color.FromArgb(25,36,44);Cursor=Cursors.Hand;
  var menu=new ContextMenuStrip();ContextMenuStrip=menu;
  small=new ToolStripMenuItem("仅显示圆环");small.CheckOnClick=true;
  small.CheckedChanged+=delegate{compact=small.Checked;expanded=false;};menu.Items.Add(small);
  menu.Items.Add("恢复默认位置（分享按钮左侧）",null,delegate{pinned=null;SavePosition();});
  var zoomMenu=new ToolStripMenuItem("整体大小");
  foreach(int value in new[]{65,75,85,100,125,150,175,200,250,300}){
   int target=value;
   zoomMenu.DropDownItems.Add(value+"%",null,delegate{wide=tall=target;SavePosition();});
  }
  menu.Items.Add(zoomMenu);
  menu.Items.Add("恢复默认大小",null,delegate{wide=tall=100;SavePosition();});
  menu.Items.Add(new ToolStripSeparator());
  var caption=new ToolStripLabel("背景透明度  "+transparency+"%");
  menu.Items.Add(caption);
  var slider=new TrackBar{Minimum=0,Maximum=100,Value=transparency,SmallChange=1,LargeChange=10,
      TickFrequency=10,AutoSize=false,Width=218,Height=36,BackColor=SystemColors.Menu};
  var host=new ToolStripControlHost(slider);
  menu.Items.Add(host);
  slider.ValueChanged+=delegate{
   transparency=slider.Value;
   caption.Text="背景透明度  "+transparency+"%";
   Present();
  };
  menu.Closed+=delegate{SavePosition();};
  menu.Items.Add("恢复默认透明度（100%）",null,delegate{slider.Value=100;SavePosition();});
  menu.Items.Add(new ToolStripSeparator());
  string link=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"Codex Context Meter.lnk");
  var auto=new ToolStripMenuItem("登录 Windows 时启动");auto.Checked=File.Exists(link);
  auto.Click+=delegate{
   try{
    if(auto.Checked){File.Delete(link);}else{
     dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
     dynamic sc=shell.CreateShortcut(link);sc.TargetPath=Application.ExecutablePath;sc.WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory;sc.Save();
    }
    auto.Checked=File.Exists(link);
   }catch(Exception ex){MessageBox.Show(ex.Message);}
  };menu.Items.Add(auto);
  menu.Items.Add("打开安装目录",null,delegate{Process.Start("explorer.exe",AppDomain.CurrentDomain.BaseDirectory);});
  menu.Items.Add("退出用量表",null,delegate{timer.Stop();Application.Exit();});
  MouseDown+=delegate(object o,MouseEventArgs e){
   if(e.Button==MouseButtons.Left){Capture=true;BeginDrag(PointToScreen(e.Location));}
  };
  MouseMove+=delegate(object o,MouseEventArgs e){if(!pressed){Cursor=Pointer(Hit(e.Location));return;}MoveDrag(PointToScreen(e.Location));};
  MouseUp+=delegate(object o,MouseEventArgs e){
   if(e.Button==MouseButtons.Left){FinishDrag(PointToScreen(e.Location));Capture=false;Present();}
  };
  MouseCaptureChanged+=delegate{
   if(!Capture && pressed){pressed=dragging=false;Cursor=Cursors.Hand;wide=startWide;tall=startTall;ResizeFrame(initial.Width,initial.Height);Location=origin;}
  };
  timer.Interval=900;timer.Tick+=delegate{Tick();};timer.Start();
 }
 void Tick(){
  if(pressed||ContextMenuStrip.Visible)return;
  try{
   IntPtr w=GetForegroundWindow();int pid;GetWindowThreadProcessId(w,out pid);
   if(w==IntPtr.Zero||IsIconic(w)||Process.GetProcessById(pid).ProcessName!="ChatGPT"){Hide();return;}
   string id=Route();if(id==""){Hide();return;}
   Read(id);scale=GetDpiForWindow(w)/96f;
   var bounds=pinned.HasValue?System.Windows.Rect.Empty:AutomationElement.FromHandle(w).Current.BoundingRectangle;
   mini=compact;
   int width=S(BaseWidth*wide/100.0),height=S(BaseHeight*tall/100.0);
   ResizeFrame(width,height);
   Location=pinned.HasValue?Fit(pinned.Value,Size,Screen.FromPoint(pinned.Value).WorkingArea):
    BesideShare(bounds,LocateShare(w,bounds),width,height);
   string hint=cap==0?"等待该会话的用量记录":string.Format("最近一次请求估算  {0:N0} / {1:N0} tokens\n剩余约 {2:N0}   ·   {3}\n拖动中间定位，边缘调宽高，四角缩放",used,cap,Math.Max(0,cap-used),latest);
   if(hint!=last){last=hint;tip.SetToolTip(this,hint);}
   if(!Visible && w==GetForegroundWindow())Show();
   Present();
  }catch { Hide(); }
 }
 static void SelfTest(){
  string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".txt");
  try{
   var m=new Meter(temp);m.timer.Stop();
   if(m.transparency!=100)throw new Exception("default transparency");
   var panel=new System.Windows.Rect(0,0,1600,900);
   var share=new System.Windows.Rect(1430,46,30,30);
   Point anchor=m.BesideShare(panel,share,150,50);
   if(anchor.X+150!=1422 || anchor.Y+25!=61)throw new Exception("share alignment");
   if(m.BesideShare(panel,System.Windows.Rect.Empty,150,50).X!=1338)throw new Exception("fallback");
   m.Size=new Size(180,64);m.Location=new Point(20,20);
   m.BeginDrag(new Point(80,50));m.MoveDrag(new Point(180,140));
   if(m.Location!=new Point(120,110))throw new Exception("drag");
   m.FinishDrag(new Point(180,140));
   if(m.expanded||m.pinned==null)throw new Exception("drag triggered click");
   var saved=m.pinned;m.pinned=null;m.LoadPosition();
   if(m.pinned!=saved)throw new Exception("persistence");
   m.BeginDrag(new Point(125,120));m.FinishDrag(new Point(126,121));
   if(!m.expanded||m.pinned!=saved)throw new Exception("click threshold");
   if(Fit(new Point(-2500,1100),new Size(180,64),new Rectangle(-1920,0,1920,1080))!=new Point(-1920,1016))
    throw new Exception("screen bounds");
   m.expanded=false;m.Location=new Point(20,20);m.ResizeFrame(177,62);
   m.BeginDrag(new Point(195,50));m.FinishDrag(new Point(230,50));
   if(m.wide!=120||m.tall!=100)throw new Exception("width");
   var bottom=new Point(m.Left+50,m.Bottom-2);
   m.BeginDrag(bottom);m.FinishDrag(new Point(bottom.X,bottom.Y+31));
   if(m.wide!=120||m.tall!=150)throw new Exception("height");
   var corner=new Point(m.Right-7,m.Bottom-7);
   m.BeginDrag(corner);m.FinishDrag(new Point(corner.X+m.Width,corner.Y+m.Height));
   if(m.wide!=240||m.tall!=300)throw new Exception("zoom");
   m.wide=m.tall=100;m.LoadPosition();
   if(m.wide!=240||m.tall!=300)throw new Exception("saved size");
   m.wide=m.tall=100;m.pinned=null;m.SavePosition();
   if(File.Exists(temp))throw new Exception("reset");
   var match=usage.Match("{\"last_token_usage\":{\"total_tokens\":12345},\"model_context_window\":200000}");
   if(match.Groups[1].Value!="12345"||match.Groups[2].Value!="200000")throw new Exception("usage");
   m.ResizeFrame(177,62);
   TrackBar testSlider=null;
   foreach(ToolStripItem item in m.ContextMenuStrip.Items){
    var host=item as ToolStripControlHost;
    if(host!=null && host.Control is TrackBar)testSlider=(TrackBar)host.Control;
   }
   if(testSlider==null)throw new Exception("slider missing");
   var handle=m.Handle;
   foreach(int value in new[]{0,50,100}){
    testSlider.Value=value;
    if(m.transparency!=value)throw new Exception("slider update");
    using(var bmp=new Bitmap(177,62,System.Drawing.Imaging.PixelFormat.Format32bppPArgb)){
     using(var g=Graphics.FromImage(bmp))m.DrawMeter(g);
     if(Math.Abs(bmp.GetPixel(52,30).A-255*(100-value)/100.0)>1 ||
        bmp.GetPixel(12,31).A<250 || bmp.GetPixel(0,0).A!=0)throw new Exception("pixel alpha");
    }
   }
   m.transparency=43;m.SavePosition();m.transparency=0;m.LoadPosition();
   if(m.transparency!=43)throw new Exception("saved transparency");
   m.Present();
   m.Dispose();
  }finally{File.Delete(temp);}
 }
 [STAThread]static void Main(string[] args){
  SetProcessDpiAwarenessContext(new IntPtr(-4));
  Application.EnableVisualStyles();
  if(args.Length>0 && args[0]=="--self-test"){
   try{SelfTest();}catch(Exception){Environment.ExitCode=1;}
   return;
  }
  bool first;using(var mutex=new Mutex(true,"Local\\CodexContextMeter",out first)){
   if(!first)return;var app=new Meter();Application.Run();GC.KeepAlive(app);
  }
 }
}

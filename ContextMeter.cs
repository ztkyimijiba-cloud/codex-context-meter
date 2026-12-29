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
 static System.Windows.Rect Locate(IntPtr w){
  var root=AutomationElement.FromHandle(w);
  var edits=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
  var best=System.Windows.Rect.Empty;
  foreach(AutomationElement el in edits){
   var b=el.Current.BoundingRectangle;
   if(!b.IsEmpty && b.Width>160 && !el.Current.IsOffscreen && (best.IsEmpty||b.Bottom>best.Bottom))best=b;
  }
  return best;
 }
 float scale=1; bool mini=false,expanded=false; string last="";
 readonly ToolTip tip=new ToolTip();
 readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer();
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000080;return p;}}
 int S(double n){return (int)Math.Round(scale*n);}
 string Pct(){return cap==0?"—":(100.0*used/cap).ToString("0.0")+"%";}
 static string K(long n){return (n/1000.0).ToString("0.#")+"k";}
 static GraphicsPath Box(RectangleF r,float radius){
  var p=new GraphicsPath();float d=radius*2;
  p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
 }
 void Label(Graphics g,string value,float x,float y,float pts,Color c,bool bold){
  using(var font=new Font("Microsoft YaHei UI",pts*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
  using(var b=new SolidBrush(c))g.DrawString(value,font,b,x*scale,y*scale,StringFormat.GenericTypographic);
 }
 protected override void OnPaint(PaintEventArgs e){
  var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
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
 ToolStripMenuItem small;
 static Point Fit(Point p,Size size,Rectangle area){
  return new Point(Math.Max(area.Left,Math.Min(p.X,area.Right-size.Width)),
                   Math.Max(area.Top,Math.Min(p.Y,area.Bottom-size.Height)));
 }
 void LoadPosition(){
  try{
   var fields=File.ReadAllText(positionFile).Trim().Split(',');
   int x,y;
   if(fields.Length==2 && int.TryParse(fields[0],out x) && int.TryParse(fields[1],out y))
    pinned=new Point(x,y);
  }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 void SavePosition(){
  try{
   if(!pinned.HasValue){File.Delete(positionFile);return;}
   File.WriteAllText(positionFile,pinned.Value.X+","+pinned.Value.Y);
  }catch(Exception ex){MessageBox.Show("无法保存位置："+ex.Message);}
 }
 void BeginDrag(Point cursor){
  pressed=true;dragging=false;down=cursor;origin=Location;tip.Hide(this);
 }
 void MoveDrag(Point cursor){
  if(!pressed)return;
  int dx=cursor.X-down.X,dy=cursor.Y-down.Y;
  if(!dragging && Math.Abs(dx)<S(4) && Math.Abs(dy)<S(4))return;
  dragging=true;Cursor=Cursors.SizeAll;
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
  menu.Items.Add("恢复默认位置（跟随输入框）",null,delegate{pinned=null;SavePosition();});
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
  MouseMove+=delegate(object o,MouseEventArgs e){MoveDrag(PointToScreen(e.Location));};
  MouseUp+=delegate(object o,MouseEventArgs e){
   if(e.Button==MouseButtons.Left){FinishDrag(PointToScreen(e.Location));Capture=false;Invalidate();}
  };
  MouseCaptureChanged+=delegate{
   if(!Capture && pressed){pressed=dragging=false;Cursor=Cursors.Hand;Location=origin;}
  };
  timer.Interval=900;timer.Tick+=delegate{Tick();};timer.Start();
 }
 void Tick(){
  if(pressed||ContextMenuStrip.Visible)return;
  try{
   IntPtr w=GetForegroundWindow();int pid;GetWindowThreadProcessId(w,out pid);
   if(w==IntPtr.Zero||IsIconic(w)||Process.GetProcessById(pid).ProcessName!="ChatGPT"){Hide();return;}
   string id=Route();if(id==""){Hide();return;}
   var b=pinned.HasValue?System.Windows.Rect.Empty:Locate(w);if(!pinned.HasValue && b.IsEmpty){Hide();return;}
   Read(id);scale=GetDpiForWindow(w)/96f;
   var bounds=pinned.HasValue?System.Windows.Rect.Empty:AutomationElement.FromHandle(w).Current.BoundingRectangle;
   mini=compact||(!pinned.HasValue && !expanded && b.Left-bounds.Left<S(210));
   int width=S(mini?60:177),height=S(expanded&&!mini?130:62);
   int x=0,y=0;
   if(!pinned.HasValue){
   x=(int)b.Left-S(26)-width;y=(int)b.Top-S(12);
   if(x<bounds.Left+S(4)){x=(int)b.Left;y=(int)b.Top-height-S(26);}
   y=Math.Min(y,(int)bounds.Bottom-height-S(8));
   }
   if(Width!=width||Height!=height){
    Size=new Size(width,height);
    using(var path=Box(new RectangleF(0,0,width,height),S(14))){var old=Region;Region=new Region(path);if(old!=null)old.Dispose();}
   }
   Location=pinned.HasValue?Fit(pinned.Value,Size,Screen.FromPoint(pinned.Value).WorkingArea):new Point(x,y);
   string hint=cap==0?"等待该会话的用量记录":string.Format("最近一次请求估算  {0:N0} / {1:N0} tokens\n剩余约 {2:N0}   ·   {3}\n拖动定位，单击展开，右键恢复默认位置",used,cap,Math.Max(0,cap-used),latest);
   if(hint!=last){last=hint;tip.SetToolTip(this,hint);Invalidate();}
   if(!Visible && w==GetForegroundWindow())Show();Invalidate();
  }catch { Hide(); }
 }
 static void SelfTest(){
  string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".txt");
  try{
   var m=new Meter(temp);m.timer.Stop();
   m.Size=new Size(180,64);m.Location=new Point(20,20);
   m.BeginDrag(new Point(30,30));m.MoveDrag(new Point(130,120));
   if(m.Location!=new Point(120,110))throw new Exception("drag");
   m.FinishDrag(new Point(130,120));
   if(m.expanded||m.pinned==null)throw new Exception("drag triggered click");
   var saved=m.pinned;m.pinned=null;m.LoadPosition();
   if(m.pinned!=saved)throw new Exception("persistence");
   m.BeginDrag(new Point(125,120));m.FinishDrag(new Point(126,121));
   if(!m.expanded||m.pinned!=saved)throw new Exception("click threshold");
   if(Fit(new Point(-2500,1100),new Size(180,64),new Rectangle(-1920,0,1920,1080))!=new Point(-1920,1016))
    throw new Exception("screen bounds");
   m.pinned=null;m.SavePosition();
   if(File.Exists(temp))throw new Exception("reset");
   var match=usage.Match("{\"last_token_usage\":{\"total_tokens\":12345},\"model_context_window\":200000}");
   if(match.Groups[1].Value!="12345"||match.Groups[2].Value!="200000")throw new Exception("usage");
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

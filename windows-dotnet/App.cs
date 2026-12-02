using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Forms=System.Windows.Forms;
namespace Charker;
public static class Program {
 public static bool UiTest {get;private set;}
 public static bool TestMode {get;private set;}public static bool BackgroundStart {get;private set;}public static bool StartupTest {get;private set;}
 [STAThread] public static int Main(string[] args){try{return Start(args);}catch(Exception e){try{File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"startup-error.txt"),e.ToString());}catch{}Forms.MessageBox.Show("ANKER 无法启动："+e.Message,"ANKER");return 1;}}
 static int Start(string[] args){if(args.Length==2&&args[0]=="--cuktech-diagnostic")return CuktechDiagnostic.Run(args[1]);TestMode=args.Any(a=>a is "--self-test" or "--tls-self-test" or "--ui-test" or "--startup-test");if(TestMode&&string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CHARKER_DATA_DIRECTORY")))Environment.SetEnvironmentVariable("CHARKER_DATA_DIRECTORY",Path.Combine(AppContext.BaseDirectory,".isolated-tests",Guid.NewGuid().ToString("N")));BackgroundStart=args.Contains("--background");StartupTest=args.Contains("--startup-test");if(args.Contains("--self-test"))return SelfTests.Run(args.Contains("--hardware-probe"));if(args.Contains("--tls-self-test"))return TlsRegression.RunCommand();UiTest=args.Contains("--ui-test")||StartupTest;
  using var mutex=new Mutex(true,"Local\\Charker.Windows.0.5.1"+(UiTest?".Test":""),out bool first);if(!first){if(!BackgroundStart)Forms.MessageBox.Show("ANKER 已在运行，请点击右下角托盘图标打开。","ANKER");return 0;}
  var app=new System.Windows.Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};app.DispatcherUnhandledException+=(_,e)=>{Forms.MessageBox.Show(e.Exception.Message,"ANKER");e.Handled=true;};return app.Run(new MainWindow());
 }
}
public sealed class MainWindow : Window {
 DesktopWidget? widget;bool initialized;
 bool webReady, webVisible, testSuspend;
 bool sessionLocked;
 int webVisibilityRevision;
 bool CanShowWeb => IsVisible && WindowState!=WindowState.Minimized && !sessionLocked;
 readonly WebView2 web=new();readonly Controller controller;readonly Forms.NotifyIcon tray;bool exiting;int exitCode;readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(1)};readonly DispatcherTimer updates=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(33)};
 public MainWindow(){Title="ANKER · Windows · win.32";Width=1260;Height=840;MinWidth=960;MinHeight=690;WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=System.Windows.Media.Brushes.White;Content=web;
  if(Program.BackgroundStart){Opacity=0;ShowInTaskbar=false;ShowActivated=false;}
  controller=new Controller();controller.Notify=msg=>Dispatcher.BeginInvoke(()=>Post(msg));
  tray=new(){Icon=System.Drawing.SystemIcons.Application,Text="ANKER",Visible=true};try{var p=Path.Combine(AppContext.BaseDirectory,"UI","assets","AppIcon.ico");if(File.Exists(p)){tray.Icon=new System.Drawing.Icon(p);Icon=System.Windows.Media.Imaging.BitmapFrame.Create(new Uri(p));}}catch{}
  var menu=new Forms.ContextMenuStrip();menu.Items.Add("打开 ANKER",null,(_,_)=>Dispatcher.Invoke(Open));menu.Items.Add("退出 / Quit",null,(_,_)=>Dispatcher.Invoke(Exit));tray.ContextMenuStrip=menu;tray.MouseClick+=(_,e)=>{if(e.Button==Forms.MouseButtons.Left)Dispatcher.Invoke(Open);};
  Closing+=(_,e)=>{if(!exiting&&(controller.Prefs.CloseToTray||controller.Prefs.DesktopWidgetEnabled)){e.Cancel=true;Hide();}else{Microsoft.Win32.SystemEvents.SessionSwitch-=SessionSwitch;Microsoft.Win32.SystemEvents.PowerModeChanged-=PowerChanged;timer.Stop();updates.Stop();widget?.Shutdown();widget=null;controller.Dispose();tray.Dispose();System.Windows.Application.Current.Shutdown(exitCode);}};
  Microsoft.Win32.SystemEvents.SessionSwitch+=SessionSwitch;Microsoft.Win32.SystemEvents.PowerModeChanged+=PowerChanged;
  IsVisibleChanged+=(_,_)=>UpdateWebVisibility();StateChanged+=(_,_)=>UpdateWebVisibility();
  Loaded+=async(_,_)=>{if(initialized)return;initialized=true;if(Program.BackgroundStart)Hide();await Initialize();};timer.Tick+=(_,_)=>{controller.Tick();widget?.Refresh();string label=controller.TrayLabel();tray.Text=label.Length>63?label[..63]:label;};updates.Tick+=(_,_)=>{controller.PublishPending(webVisible);SyncWidget();};
 }
 void SessionSwitch(object sender,Microsoft.Win32.SessionSwitchEventArgs e){
  Dispatcher.BeginInvoke(()=>{
   if(exiting)return;
   if(e.Reason is Microsoft.Win32.SessionSwitchReason.SessionLock or Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect){sessionLocked=true;UpdateWebVisibility();controller.CaptureSession();}
   if(e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect){sessionLocked=false;UpdateWebVisibility();RestoreSession();}
  });
 }
 void PowerChanged(object sender,Microsoft.Win32.PowerModeChangedEventArgs e){
  Dispatcher.BeginInvoke(()=>{
   if(exiting)return;
   if(e.Mode==Microsoft.Win32.PowerModes.Suspend)controller.CaptureSession();
   if(e.Mode==Microsoft.Win32.PowerModes.Resume)RestoreSession();
  });
 }
 void RestoreSession(){
  if(exiting||!initialized)return;
  // Recreate a native widget whose desktop surface may have been lost at lock/resume.
  widget?.Shutdown();widget=null;SyncWidget();
  _=controller.RecoverSession();
 }
 void SyncWidget(){if(exiting)return;if(controller.Prefs.DesktopWidgetEnabled){if(widget==null){widget=new DesktopWidget(controller,Open);widget.Show();}if(!widget.IsVisible)widget.Show();if(widget.WindowState==WindowState.Minimized)widget.WindowState=WindowState.Normal;widget.Topmost=controller.Prefs.DesktopWidgetTopmost;widget.RefreshLatest();}else if(widget!=null){widget.Shutdown();widget=null;}}
 void Open(){Opacity=1;ShowInTaskbar=true;ShowActivated=true;Show();if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;Activate();}
 void UpdateWebVisibility(){
  if(exiting||!webReady||web.CoreWebView2 is not {} core)return;
  bool visible=CanShowWeb;
  int revision=++webVisibilityRevision;
  webVisible=visible;
  if(visible){
   web.Visibility=Visibility.Visible;
   if(core.IsSuspended)core.Resume();
   controller.RequestUiSnapshot();
  }
  Post(new{type="visibility",visible});
  if(!visible){
   web.Visibility=Visibility.Hidden;
   if(!Program.UiTest||testSuspend)_=SuspendHiddenWeb(core,revision);
  }
 }
 async Task SuspendHiddenWeb(CoreWebView2 core,int revision){
  // Let the visibility message stop page animations before suspending its scripts.
  await Task.Delay(150);
  if(exiting||revision!=webVisibilityRevision||webVisible)return;
  try{
   await core.TrySuspendAsync();
   if(!exiting&&webVisible&&core.IsSuspended)core.Resume();
  }catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.COMException){
   Debug.WriteLine("WebView suspension unavailable: "+e.Message);
  }
 }
 async Task<object> TestWebSuspension(CoreWebView2 core,bool minimize){
  testSuspend=true;
  if(minimize)WindowState=WindowState.Minimized;else Hide();
  try{
   for(int i=0;i<30&&!core.IsSuspended;i++)await Task.Delay(100);
   return new{suspended=core.IsSuspended,background=!webVisible,widget=widget?.IsVisible??false};
  }finally{testSuspend=false;Open();}
 }
 void Exit(){exiting=true;Close();}
 async Task Initialize(){try{
   Directory.CreateDirectory(Store.Root);var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Store.Root,"WebView"));await web.EnsureCoreWebView2Async(env);var core=web.CoreWebView2;
   core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.IsStatusBarEnabled=false;core.Settings.IsPasswordAutosaveEnabled=false;core.Settings.IsGeneralAutofillEnabled=false;
   core.SetVirtualHostNameToFolderMapping("charker.local",Path.Combine(AppContext.BaseDirectory,"UI"),CoreWebView2HostResourceAccessKind.DenyCors);
   core.NavigationStarting+=(_,e)=>{if(!e.Uri.StartsWith("https://charker.local/",StringComparison.OrdinalIgnoreCase))e.Cancel=true;};core.NewWindowRequested+=(_,e)=>e.Handled=true;core.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
   core.WebMessageReceived+=async(_,e)=>{if(!e.Source.StartsWith("https://charker.local/",StringComparison.OrdinalIgnoreCase))return;try{var msg=JsonNode.Parse(e.WebMessageAsJson)!.AsObject();string id=msg["id"]!.ToString();if(Program.UiTest&&msg["action"]?.ToString()=="__testWebSuspension"){var suspension=await TestWebSuspension(core,(bool?)msg["args"]?["minimize"]==true);Post(new{type="response",id,ok=true,result=suspension});return;}if(Program.UiTest&&msg["action"]?.ToString()=="__testStartup"){if((bool?)msg["args"]?["open"]==true)Open();if((bool?)msg["args"]?["restore"]==true){widget?.Hide();RestoreSession();}Post(new{type="response",id,ok=true,result=new{background=Program.BackgroundStart,visible=IsVisible,showInTaskbar=ShowInTaskbar,opacity=Opacity,tray=tray.Visible,widget=widget?.IsVisible??false}});return;}if(Program.UiTest&&msg["action"]?.ToString()=="__testWidget"){SyncWidget();if(widget!=null&&(bool?)msg["args"]?["tryClose"]==true)widget.Close();if(widget!=null&&msg["args"]?["left"] is JsonValue lx&&lx.TryGetValue<double>(out var px))widget.Left=px;if(widget!=null&&msg["args"]?["top"] is JsonValue ty&&ty.TryGetValue<double>(out var py))widget.Top=py;if((bool?)msg["args"]?["hideMain"]==true)Hide();if((bool?)msg["args"]?["showMain"]==true)Show();widget?.Refresh(msg["args"]?["at"] is JsonValue testClock ? DateTimeOffset.FromUnixTimeMilliseconds(testClock.GetValue<long>()) : null);if(widget!=null){widget.UpdateLayout();var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(widget.ActualWidth*2),(int)Math.Ceiling(widget.ActualHeight*2),192,192,System.Windows.Media.PixelFormats.Pbgra32);bitmap.Render(widget);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var file=File.Create(Path.Combine(AppContext.BaseDirectory,msg["args"]?["at"]!=null?"widget-compact.png":"widget-preview.png"));encoder.Save(file);}Post(new{type="response",id,ok=true,result=new{details=widget?.Inspect(),mainVisible=IsVisible,models=controller.WidgetReadings().Select(d=>d.Model).ToArray(),visible=widget?.IsVisible??false,topmost=widget?.Topmost??false,left=widget?.Left,top=widget?.Top}});return;}if(Program.UiTest&&msg["action"]?.ToString()=="__testHold"){if((bool?)msg["args"]?["hold"]==true)timer.Stop();else timer.Start();Post(new{type="response",id,ok=true,result=true});return;}if(Program.UiTest&&msg["action"]?.ToString()=="__testPreview"){string model=msg["args"]?["model"]?.ToString()=="AD1204U"?"AD1204U":msg["args"]?["model"]?.ToString()=="A2345"?"A2345":"A2687";string view=msg["args"]?["view"]?.ToString()??"";string suffix=new[]{"front","right","oblique","ports","back","single-c2","single-a","idle"}.Contains(view)?"-"+view:"";using var image=File.Create(Path.Combine(AppContext.BaseDirectory,"ui-test-"+model+suffix+".png"));await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image);Post(new{type="response",id,ok=true,result=true});return;}if(Program.UiTest&&msg["action"]?.ToString()=="__testResult"){File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"ui-test-results.json"),msg["args"]!.ToJsonString(new(){WriteIndented=true}));using var capture=File.Create(Path.Combine(AppContext.BaseDirectory,"ui-test-preview.png"));await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,capture);exitCode=(bool?)msg["args"]?["ok"]==true?0:1;_ = Dispatcher.BeginInvoke(Exit);return;}if(msg["action"]?.ToString()=="resetWidgetPosition"){if(widget!=null)widget.ResetPosition();else{controller.Prefs.DesktopWidgetLeft=null;controller.Prefs.DesktopWidgetTop=null;Store.Write("settings.json",controller.Prefs);}Post(new{type="response",id,ok=true,result=true});return;}var result=await controller.Handle(msg["action"]!.ToString(),msg["args"] as JsonObject??new JsonObject());Post(new{type="response",id,ok=true,result});}catch(Exception ex){string? id=null;try{id=JsonNode.Parse(e.WebMessageAsJson)?["id"]?.ToString();}catch{}Post(new{type="response",id,ok=false,error=ex is TimeoutException?"设备没有在规定时间内确认，请检查连接后重试。":ex.Message});}};
   core.NavigationCompleted+=async(_,e)=>{
    if(!e.IsSuccess||exiting)return;
    webReady=true;UpdateWebVisibility();
    if(Program.UiTest){
     await Task.Delay(1500);
     string driver=Path.Combine(AppContext.BaseDirectory,"UI",Program.StartupTest?"startup-test-driver.js":"test-driver.js");
     if(!exiting&&File.Exists(driver))await core.ExecuteScriptAsync(File.ReadAllText(driver));
    }
   };
   core.Navigate("https://charker.local/index.html");timer.Start();updates.Start();if(!Program.UiTest)_=controller.ConnectSavedAtStartup();
  }catch(WebView2RuntimeNotFoundException){Content=new TextBlock{Text="缺少 Microsoft Edge WebView2 运行时。\n请先运行同文件夹中的 WebView2 安装程序，然后重新打开 ANKER。",Margin=new Thickness(40),FontSize=20,TextWrapping=TextWrapping.Wrap};}catch(Exception e){Content=new TextBlock{Text="ANKER 启动失败：\n"+e.Message,Margin=new Thickness(40),FontSize=18,TextWrapping=TextWrapping.Wrap};}}
 void Post(object o){if(web.CoreWebView2!=null)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(o,Store.Json));}
}
public sealed class Controller : IDisposable {
 CancellationTokenSource? cloudAttempt;Task? cloudRetryTask;CloudDevice? lastCloudDevice;SavedDevice? cloudTarget;
 readonly CuktechBluetooth cuktech=new();readonly CuktechSecrets cuktechSecrets=new();readonly XiaomiCloud xiaomi=new();
 readonly SessionRecovery sessionRecovery=new();readonly StartupConnections startup=new();readonly CloudReconnect cloudReconnect=new();readonly WindowsStartup windowsStartup=new(Program.TestMode);readonly System.Collections.Concurrent.ConcurrentDictionary<string,byte> connecting=new();volatile bool disposed;readonly System.Collections.Concurrent.ConcurrentDictionary<string,int> connectionGeneration=new();
 public void CaptureSession(){
  sessionRecovery.Capture(new[]{ble.State,cuktech.State}.Where(s=>s.Connected)
   .Select(DeviceRegistry.FromState).ToArray());
 }
 public Task RecoverSession()=>sessionRecovery.Resume(
  d=>{var s=ModelState(d.Model);return s.Connected&&!s.Stale;},
  async(d,ct)=>{
   if(disposed||!Prefs.Devices.Any(p=>DeviceRegistry.Same(p,d)))return;
   if(connecting.ContainsKey(d.Model))throw new IOException("正在等待现有连接完成");
   // A stale connected GATT object must be released before opening a new session.
   CancelConnection(d.Model);
   await ConnectDevice(d,ct);
  },AddLog);
 public Task ConnectSavedAtStartup()=>startup.Run(Prefs.Devices.ToArray(),d=>ConnectDevice(d),(d,e)=>{if(!disposed)AddLog($"{(d.Model==CuktechProtocol.Model?"酷态科 10 Ultra":d.Model=="A2687"?"160W":"250W")} 启动连接失败{(d.Model!="A2345"?"，后续请手动连接":"，将进行限时自动重连")}：{e.Message}");});
 async Task ConnectDevice(SavedDevice saved,CancellationToken ct=default,bool automatic=false){
  if(saved.Model=="A2345"&&!automatic){StopCloudRetries();if(cloudRetryTask is {} previous)await previous;cloudTarget=saved;}
  if(disposed)throw new ObjectDisposedException(nameof(Controller));if(!connecting.TryAdd(saved.Model,0))throw new IOException("该设备正在连接，请稍候。");var generation=connectionGeneration.GetValueOrDefault(saved.Model);
  try{if(saved.Model==CuktechProtocol.Model){var mac=saved.HardwareAddress??CuktechProtocol.Mac(ulong.Parse(saved.Id));var token=cuktechSecrets.Get(mac)??throw new IOException("请在设备与连接中为酷态科导入 Token");await cuktech.Connect(ulong.Parse(saved.Id),token,ct);if(!disposed&&generation==connectionGeneration.GetValueOrDefault(saved.Model))Remember(cuktech.State);else cuktech.Disconnect();}
   else if(saved.Model=="A2687"){if(ble.State.Connected&&ble.State.Id==saved.Id)return;await ble.Connect(ulong.Parse(saved.Id),Prefs.OwnerId,Prefs.Country,ct);ct.ThrowIfCancellationRequested();if(!disposed&&generation==connectionGeneration.GetValueOrDefault(saved.Model))Remember(ble.State);else ble.Dispose();}
   else{if(cloud.State.Connected&&cloud.State.Id==saved.Id){cloudReconnect.Connected(saved.Id);return;}cloud.State.Status="正在恢复已保存的云端设备…";Changed();var device=automatic&&lastCloudDevice?.Serial==saved.Id?lastCloudDevice:(await api.Devices(ct)).FirstOrDefault(d=>d.Serial==saved.Id)??throw new IOException("账号中找不到已保存的设备，请手动选择。");ct.ThrowIfCancellationRequested();if(disposed||generation!=connectionGeneration.GetValueOrDefault(saved.Model))throw new OperationCanceledException("已取消连接。");lastCloudDevice=device;await cloud.Connect(device,ct);ct.ThrowIfCancellationRequested();if(disposed||generation!=connectionGeneration.GetValueOrDefault(saved.Model))throw new OperationCanceledException("已取消连接。");if(!cloud.State.Connected)throw new IOException("云端连接已中断");lastCloudDevice=device;Remember(cloud.State);cloudReconnect.Connected(saved.Id);}
  }catch{if(saved.Model=="A2345"&&automatic&&ct.IsCancellationRequested)cloud.Disconnect();if(!disposed&&generation==connectionGeneration.GetValueOrDefault(saved.Model)){if(saved.Model=="A2687"&&A2687Model.OtherSerial(ble.State.SerialNumber)){DeviceRegistry.Remember(Prefs.ExcludedBluetoothDevices,DeviceRegistry.FromState(ble.State));RemoveOtherBluetoothModels();Save();}var state=ModelState(saved.Model);state.Status=saved.Model==CuktechProtocol.Model?$"连接失败（{cuktech.Phase}），请手动重试":"连接失败，请手动重试";if(saved.Model=="A2345"&&!automatic&&cloudReconnect.Failed(saved.Id,reconnectNow()))state.Status="连接失败，2 秒后自动重连（20 秒内）";Changed();}throw;}finally{connecting.TryRemove(saved.Model,out _);Changed();}
 }
 void StopCloudRetries(){cloudReconnect.Cancel();cloudTarget=null;cloudAttempt?.Cancel();}
 void CancelConnection(string model){connectionGeneration.AddOrUpdate(model,1,(_,n)=>n+1);if(model==CuktechProtocol.Model)cuktech.Disconnect();else if(model=="A2687")ble.Dispose();else{StopCloudRetries();cloud.Disconnect();}}
 public Preferences Prefs {get;}=Store.Read<Preferences>("settings.json")??new();readonly BluetoothLink ble=new();readonly CloudApi api;readonly Func<DateTimeOffset> reconnectNow;readonly CloudLink cloud;readonly EnergyHistory history=new();readonly MatterBridge matter=new();DeviceState demo=DeviceState.Empty("A2687",demo:true);string active="A2687";bool simulation;int ticks;readonly Queue<object> log=new();
 public Action<object>? Notify;DeviceState ModelState(string model)=>model==CuktechProtocol.Model?cuktech.State:model=="A2687"?ble.State:cloud.State;
 public DeviceState Current=>simulation?demo:ModelState(active);
 public Controller():this(new CloudApi(),()=>DateTimeOffset.UtcNow){}
 internal Controller(CloudApi cloudApi,Func<DateTimeOffset> clock){api=cloudApi;reconnectNow=clock;cloud=new(api);Prefs.StartWithWindows=windowsStartup.Enabled;if(!Program.TestMode&&Prefs.StartWithWindows)windowsStartup.Set(true);RemoveOtherBluetoothModels();DeviceRegistry.Normalize(Prefs.Devices);ble.KnownDevices(Prefs.Devices,Prefs.ExcludedBluetoothDevices);cuktech.Changed+=Changed;cuktech.Error+=AddLog;ble.Changed+=Changed;cloud.Changed+=Changed;ble.Error+=AddLog;cloud.Error+=AddLog;matter.Message+=m=>Notify?.Invoke(new{type="matter",data=m});matter.Control=SetPort;}
 void AddLog(string message){lock(log){log.Enqueue(new{at=DateTimeOffset.Now.ToString("HH:mm:ss"),message});while(log.Count>100)log.Dequeue();}Changed();}
 readonly LatestStateSignal pendingState=new();int historyBusy;
 long widgetRevision;public long WidgetRevision=>Interlocked.Read(ref widgetRevision);
 readonly PowerHistory chartHistory=new();
 void Changed(){Interlocked.Increment(ref widgetRevision);if(!disposed&&!cloud.State.Connected&&cloudReconnect.Dropped(reconnectNow())){cloud.State.Status="云端连接中断，2 秒后自动重连（20 秒内）";lock(log){log.Enqueue(new{at=DateTimeOffset.Now.ToString("HH:mm:ss"),message="250W 意外断连，在第 2、4、…、18 秒重连，第 20 秒停止。"});while(log.Count>100)log.Dequeue();}}chartHistory.Record(cuktech.State);chartHistory.Record(ble.State);chartHistory.Record(cloud.State);if(simulation)chartHistory.Record(demo);pendingState.Set();}
 async Task RetryCloud(CloudReconnect.Attempt attempt){
  using var timeout=new CancellationTokenSource();cloudAttempt=timeout;
  try{if(disposed||(cloud.State.Connected&&cloud.State.Id==attempt.Id)||!cloudReconnect.IsCurrent(attempt))return;var saved=cloudTarget?.Id==attempt.Id?cloudTarget:Prefs.Devices.LastOrDefault(d=>d.Model=="A2345"&&d.Id==attempt.Id);if(saved==null){StopCloudRetries();cloud.State.Status="设备已移除，请手动连接";Changed();return;}
   var remaining=attempt.Deadline-reconnectNow();if(remaining<=TimeSpan.Zero)throw new TimeoutException("本次重连时段已结束");timeout.CancelAfter(remaining);AddLog($"正在自动重连 250W（{attempt.Number}/{CloudReconnect.MaximumAttempts}，第 20 秒前停止）…");await ConnectDevice(saved,timeout.Token,true);timeout.CancelAfter(Timeout.InfiniteTimeSpan);AddLog("250W 自动重连成功，停止本轮剩余尝试。");
  }catch(Exception e){if(!disposed&&cloudReconnect.IsCurrent(attempt)){cloud.State.Status=attempt.Number==CloudReconnect.MaximumAttempts?"限时自动重连仍未成功，请手动连接":$"重连 {attempt.Number}/{CloudReconnect.MaximumAttempts} 未成功，等待下一次";AddLog(attempt.Number==CloudReconnect.MaximumAttempts?"250W 限时自动重连已结束，不再自动尝试，请手动连接。":$"250W 第 {attempt.Number}/{CloudReconnect.MaximumAttempts} 次重连未成功："+(e is OperationCanceledException?"本次 2 秒超时":e.Message));}}
  finally{if(ReferenceEquals(cloudAttempt,timeout))cloudAttempt=null;cloudReconnect.Finished(attempt);}
 }
 public void RequestUiSnapshot()=>pendingState.Set();
 public void PublishPending(bool publishUi=true){if(!disposed&&cloudReconnect.Expire(reconnectNow())){cloud.State.Status="自动重连窗口已结束，请手动连接";Changed();}if(!disposed&&cloudReconnect.Take(reconnectNow()) is {} retry)cloudRetryTask=RetryCloud(retry);if(publishUi&&pendingState.Take())Notify?.Invoke(new{type="state",data=Snapshot()});}
 JsonNode? Frozen(DeviceState state){lock(state.Sync){var json=JsonSerializer.SerializeToNode(state,Store.Json);var points=chartHistory.Read(state);var latest=points.LastOrDefault();json!["confirmedPorts"]=JsonSerializer.SerializeToNode(state.Ports.Select((p,i)=>state.Connected&&!state.Stale&&p.On!=false&&p.Power>PowerCurve.Minimum&&latest is {} point&&point.At==state.Updated?.ToUnixTimeMilliseconds()&&point.PlotValues?[i]>PowerCurve.Minimum).ToArray());var saved=Prefs.Devices.LastOrDefault(d=>DeviceRegistry.Same(d,DeviceRegistry.FromState(state)));if(saved?.Alias is {Length:>0} alias){json["name"]=alias;json["alias"]=alias;}return json;}}
 object[] Logs(){lock(log)return log.ToArray();}
 object Snapshot(){var points=chartHistory.Read(Current);return new{device=Frozen(Current),devices=new[]{Frozen(ble.State),Frozen(cloud.State),Frozen(cuktech.State)},chartSeries=points,chartCeiling=ChartCeiling(points),prefs=Prefs,candidates=ble.Candidates,cuktechCandidates=cuktech.Candidates,account=api.Auth is {} a?new{a.UserId,a.Nickname,a.Country}:null,logs=Logs(),matter=matter.Status};}
 public double ChartCeiling(DeviceState state)=>ChartCeiling(chartHistory.Read(state));
 static double ChartCeiling(ChartSample[] points)=>PowerCurve.Ceiling(points.SelectMany(p=>p.PlotValues??p.Values));
 void Save(){ble.KnownDevices(Prefs.Devices,Prefs.ExcludedBluetoothDevices);Store.Write("settings.json",Prefs);}
 public void Tick(){ticks++;if(simulation){double t=ticks/9.0;foreach(var p in demo.Ports){if(p.On==false){p.Power=p.Voltage=p.Current=0;continue;}p.Voltage=p.Index==0?20:p.Index==1?9:5;double basis=p.Index==0?65:p.Index==1?19:p.Index==2?7:p.Index==3?12:3;p.Power=Math.Max(0,basis+Math.Sin(t+p.Index)*basis*.1);p.Current=p.Power/p.Voltage;p.On=true;p.Status=1;p.Cable="5A · 100W";p.Protocol="USB PD";if(p.Countdown is >0)p.Countdown--;if(p.Countdown==0)p.On=false;}demo.Updated=DateTimeOffset.UtcNow;}
  if(Interlocked.CompareExchange(ref historyBusy,1,0)==0){var a=ble.State;var b=cloud.State;_=Task.Run(()=>{try{lock(a.Sync)history.Record(a);lock(b.Sync)history.Record(b);lock(cuktech.State.Sync)history.Record(cuktech.State);}catch(IOException){AddLog("历史记录写入失败，请检查磁盘空间。");}finally{Interlocked.Exchange(ref historyBusy,0);}});}if(ticks%2==0)matter.Update(Current,Prefs.AllowPortControl);Changed();
 }
 internal long? LastWidgetLoad(DeviceState state)=>chartHistory.LastWidgetLoad(state);
 public ChartSample[] WidgetChart(DeviceState state)=>chartHistory.Read(state).Where(p=>p.At>=DateTimeOffset.UtcNow.AddSeconds(-60).ToUnixTimeMilliseconds()).ToArray();
 public DeviceState[] WidgetReadings()=>new[]{CopyWidget(simulation&&active=="A2687"?demo:ble.State),CopyWidget(simulation&&active=="A2345"?demo:cloud.State),CopyWidget(simulation&&active==CuktechProtocol.Model?demo:cuktech.State)};
 DeviceState CopyWidget(DeviceState state)=>Frozen(state)!.Deserialize<DeviceState>(Store.Json)!;
 public string TrayLabel(){var s=Current;if(!s.Connected||s.Stale)return "ANKER · "+s.Status;var template=Prefs.TrayTemplate.Replace("{total}",s.Total.ToString("F1"));foreach(var p in s.Ports)template=template.Replace("{"+p.Name.ToLowerInvariant()+"}",p.Power.ToString("F1"));return (s.Demo?"模拟 · ":"")+template;}
 public async Task<object?> Handle(string action,JsonObject a){
  if(action is "connectBle" or "connectCuktech" or "connectCloud" or "forgetDevice" or "disconnect")await sessionRecovery.Stop();
  DevicePermissions.Check(action,Current.Connected,Prefs.AllowPortControl,Prefs.AllowExperimental);switch(action){
  case "init":return Snapshot();
  case "__testTelemetry":{if(!Program.UiTest||!Current.Demo)throw new InvalidOperationException("Simulation test only");demo.Id=S(a,"id");demo.Updated=DateTimeOffset.FromUnixTimeMilliseconds((long)a["at"]!);var powers=a["powers"]!.Deserialize<double[]>()!;for(int i=0;i<demo.Ports.Count;i++){demo.Ports[i].Power=powers[i];demo.Ports[i].Voltage=5;demo.Ports[i].Current=powers[i]/5;demo.Ports[i].On=true;demo.Ports[i].Status=1;}Changed();return Snapshot();}
  case "__testSaved":if(!Program.UiTest)throw new InvalidOperationException("Test mode only");Prefs.Devices=a["devices"]!.Deserialize<List<SavedDevice>>(Store.Json)!;RemoveOtherBluetoothModels();DeviceRegistry.Normalize(Prefs.Devices);Save();Changed();return true;
  case "scanCuktech":await cuktech.Scan();return true;
  case "stopScanCuktech":cuktech.StopScan();return true;
  case "xiaomiQr":return await xiaomi.Start();
  case "xiaomiPoll":return await xiaomi.Poll(S(a,"region"));
  case "importCuktech":{var mac=S(a,"mac");var d=xiaomi.Select(mac);cuktechSecrets.Put(mac,d.Token);DeviceRegistry.Remember(Prefs.Devices,new(CuktechProtocol.Address(mac).ToString(),CuktechProtocol.Model,d.Name,HardwareAddress:CuktechProtocol.Mac(CuktechProtocol.Address(mac))));Save();Changed();return true;}
  case "connectCuktech":{simulation=false;active=CuktechProtocol.Model;var address=CuktechProtocol.Address(S(a,"mac"));var mac=CuktechProtocol.Mac(address);var token=S(a,"token");if(token.Length>0)cuktechSecrets.Put(mac,token);await ConnectDevice(new(address.ToString(),CuktechProtocol.Model,"酷态科 10 Ultra",HardwareAddress:mac));return true;}
  case "scan":await ble.Scan();return true;
  case "stopScan":ble.StopScan();return true;
  case "select":active=S(a,"model")==CuktechProtocol.Model?CuktechProtocol.Model:S(a,"model")=="A2345"?"A2345":"A2687";simulation=false;Changed();return true;
  case "demo":simulation=true;active=S(a,"model")==CuktechProtocol.Model?CuktechProtocol.Model:S(a,"model")=="A2345"?"A2345":"A2687";demo=DeviceState.Empty(active,"demo",true);demo.Connected=true;demo.Status="模拟设备 · 数据不写入历史";demo.Settings["brightness"]=70;demo.Settings["mode"]=active=="A2687"?0:1;Changed();return true;
  case "connectBle":simulation=false;active="A2687";Prefs.OwnerId=S(a,"owner");Save();await ConnectDevice(new(S(a,"address"),"A2687",""));return true;
  case "disconnect":if(simulation){demo.Connected=false;simulation=false;}else CancelConnection(active);Changed();return true;
  case "sms":await api.Sms(S(a,"account"));return true;
  case "login":await api.Login(S(a,"account"),S(a,"secret"),S(a,"country"));Prefs.OwnerId=api.Auth!.UserId;Prefs.Country=api.Auth.Country;Save();Changed();return await api.Devices();
  case "logout":CancelConnection("A2345");api.Logout();Changed();return true;
  case "cloudDevices":return await api.Devices();
  case "connectCloud":simulation=false;active="A2345";await ConnectDevice(new(S(a,"serial"),"A2345",""));return true;
  case "prefs":UpdatePrefs(a);Save();Changed();return true;
  case "renameDevice":{var old=Prefs.Devices.FirstOrDefault(d=>d.Id==S(a,"id")&&d.Model==S(a,"model"))??throw new ArgumentException("找不到已保存的设备");string name=S(a,"name").Trim();if(name.Length==0||name.Length>40||name.Any(char.IsControl))throw new ArgumentException("名称须为 1–40 个字符");Prefs.Devices[Prefs.Devices.IndexOf(old)]=old with{Alias=name};Save();Changed();return true;}
  case "forgetDevice":{var old=Prefs.Devices.FirstOrDefault(d=>d.Id==S(a,"id")&&d.Model==S(a,"model"))??throw new ArgumentException("找不到已保存的设备");if(connecting.ContainsKey(old.Model))throw new IOException("请等待正在进行的连接结束后再移除。");if(old.Model=="A2345"&&cloudTarget?.Id==old.Id)StopCloudRetries();if(old.Model==CuktechProtocol.Model&&old.HardwareAddress is {} mac)cuktechSecrets.Remove(mac);Prefs.Devices.Remove(old);Save();Changed();return true;}
  case "port":await SetPort(I(a,"port"),B(a,"on"));return true;
  case "timer":{if(Current.Model==CuktechProtocol.Model)throw new InvalidOperationException("10 Ultra 倒计时协议尚未核实，暂不提供写入");GatePort();int p=Port(a),secs=I(a,"seconds");if(secs<0||secs>86400)throw new ArgumentException("倒计时范围为 0–86400 秒");if(Current.Demo){foreach(var port in demo.Ports.Where(x=>demo.Model=="A2345"?Math.Min(x.Index,4)==Math.Min(p,4):x.Index==p))port.Countdown=secs==0?null:(uint)secs;Changed();return true;}await Command(0x209,Current.Model=="A2687"?[Wire.U8(0xa2,p),Wire.Block(0xa3,BitConverter.GetBytes((uint)secs))]:[Wire.F(0xa2,(byte)Math.Min(p,4)),Wire.F(0xa3,new[]{(byte)(secs>0?1:0)}.Concat(BitConverter.GetBytes((uint)secs)).ToArray())]);return true;}
  case "schedule":{GatePort();Require250();int p=Port(a),hour=I(a,"hour"),minute=I(a,"minute"),days=I(a,"days"),slot=I(a,"slot");if(hour<0||hour>23||minute<0||minute>59||days<0||days>127||slot<0||slot>1)throw new ArgumentException("定时参数无效");await Command(0x208,[Wire.F(0xa2,(byte)Math.Min(p,4)),Wire.F(0xa3,(byte)slot),Wire.F(0xa4,(byte)(B(a,"enabled")?1:0),(byte)hour,(byte)minute,(byte)days)]);return true;}
  case "setting":await Setting(S(a,"key"),I(a,"value"));return true;
  case "custom":await Custom(a);return true;
  case "clockSchedule":{Require250();Experimental();var b=Numbers(a,"values");if(b.Length!=5||b[0]>23||b[1]>59||b[2]>23||b[3]>59||b[4]>127)throw new ArgumentException("时钟定时无效");await Command(0x213,[Wire.F(0xa2,b)]);return true;}
  case "theme":await Theme(a);return true;
  case "cloudList":return await CloudList(S(a,"kind"));
  case "cloudChange":await CloudChange(S(a,"kind"),a["value"] as JsonObject??new JsonObject());return true;
  case "upload":return await Upload();
  case "history":return ReadHistory(I(a,"days",1));
  case "export":return Export(S(a,"format"),I(a,"days",30));
  case "matterStart":await matter.Start(Current.Model,Store.Root);matter.Update(Current,Prefs.AllowPortControl);return matter.Status;
  case "matterStop":matter.Dispose();Changed();return true;
  case "openData":Process.Start(new ProcessStartInfo("explorer.exe",Store.Root){UseShellExecute=true});return true;
  case "about":return new{version="0.5.1-win.32",upstream="https://github.com/qzz0518/Charker",note="Windows 移植版；BLE / 云端 / Matter 尚需实际设备联调。"};
  default:throw new ArgumentException("未知操作");
 }}
 static string S(JsonObject a,string key)=>a[key]?.ToString()??"";
 static int I(JsonObject a,string key,int fallback=0)=>int.TryParse(S(a,key),out int n)?n:fallback;
 static bool B(JsonObject a,string key)=>a[key]?.ToString() is "true" or "True" or "1";
 static byte[] Numbers(JsonObject a,string key)=>(a[key] as JsonArray??[]).Select(x=>checked((byte)(int)x!)).ToArray();
 void RemoveOtherBluetoothModels(){var other=Prefs.Devices.Where(d=>d.Model=="A2687"&&(A2687Model.OtherSerial(d.SerialNumber)||Prefs.ExcludedBluetoothDevices.Any(e=>DeviceRegistry.Same(d,e)))).ToArray();if(other.Length==0)return;if(!File.Exists(Path.Combine(Store.Root,"settings-before-model-filter.json")))Store.Write("settings-before-model-filter.json",Prefs);foreach(var d in other){Prefs.Devices.Remove(d);DeviceRegistry.Remember(Prefs.ExcludedBluetoothDevices,d);}Store.Write("settings.json",Prefs);}
 void Remember(DeviceState d){DeviceRegistry.Remember(Prefs.Devices,DeviceRegistry.FromState(d));Save();}
 void GatePort(){if(!Prefs.AllowPortControl)throw new InvalidOperationException("请先在设置中打开“允许端口开关”。");if(!Current.Connected)throw new IOException("请先连接充电器");}
 void Experimental(){if(!Prefs.AllowExperimental)throw new InvalidOperationException("请先在设置中打开“允许实验性控制”。");}
 void Require250(){if(Current.Model!="A2345")throw new InvalidOperationException("此功能适用于 250W（A2345）");}
 int Port(JsonObject a){int p=I(a,"port");if(p<0||p>=Current.Ports.Count)throw new ArgumentException("无效端口");return p;}
 async Task Command(ushort opcode,IEnumerable<Field> fields,bool longFields=false){if(!Current.Connected)throw new IOException("请先连接充电器");if(Current.Demo){AddLog($"模拟命令 0x{opcode:X4}");return;}if(Current.Model==CuktechProtocol.Model)throw new InvalidOperationException("此功能不适用于酷态科 10 Ultra");if(Current.Model=="A2687")await ble.Command(opcode,fields);else await cloud.Command(opcode,fields,longFields);AddLog($"命令 0x{opcode:X4} 已由设备确认");}
 async Task SetPort(int p,bool on){GatePort();if(p<0||p>=Current.Ports.Count)throw new ArgumentException("无效端口");if(Current.Demo){foreach(var port in demo.Ports.Where(x=>demo.Model=="A2345"?Math.Min(x.Index,4)==Math.Min(p,4):x.Index==p))port.On=on;Changed();return;}if(Current.Model==CuktechProtocol.Model){await cuktech.SetPort(p,on);Changed();return;}await Command(0x207,Current.Model=="A2687"?[Wire.U8(0xa2,p),Wire.U8(0xa3,on?1:0)]:[Wire.F(0xa2,(byte)Math.Min(p,4)),Wire.F(0xa3,(byte)(on?1:0))]);}
 async Task Setting(string key,int value){if(Current.Model==CuktechProtocol.Model){Experimental();int id=key switch{"mode"=>5,"timeout"=>6,"language"=>13,"usbAlwaysOn"=>15,"idleScreen"=>19,"directionLock"=>20,_=>throw new ArgumentException("此设置不适用于酷态科")};if(Current.Demo){demo.Settings[key]=value;Changed();return;}await cuktech.Set(id,value);Changed();return;}bool c=Current.Model=="A2345";ushort op;int min=0,max;
  switch(key){case "brightness":op=0x204;min=c?20:0;max=100;if(c&&value%5!=0)throw new ArgumentException("亮度步进为 5%");break;case "timeout":op=0x203;max=4;break;case "language":if(c)throw new ArgumentException("250W 无此控制接口");op=0x202;max=3;break;case "orientation":if(c)throw new ArgumentException("250W 无此控制接口");op=0x20b;max=3;break;case "gyro":if(c)throw new ArgumentException("250W 无此控制接口");op=0x20d;max=1;break;case "fixed":if(c)throw new ArgumentException("250W 无此控制接口");Experimental();op=0x205;max=1;break;case "mode":Experimental();op=0x206;min=c?1:0;max=c?4:1;break;
   case "knob":Require250();Experimental();op=0x20e;max=1;break;case "hour":Require250();Experimental();op=0x210;max=1;break;case "holiday":Require250();Experimental();op=0x20f;max=1;break;case "showTime":Require250();Experimental();op=0x222;max=1;break;case "priority":Require250();Experimental();op=0x20c;max=15;if(System.Numerics.BitOperations.PopCount((uint)value)>2)throw new ArgumentException("最多选择两个优先端口");break;
   case "ufcs":Require250();Experimental();op=0x215;max=1;break;case "identify":Require250();Experimental();op=0x223;max=1;break;case "compatibility":Require250();Experimental();op=0x214;max=1;break;default:throw new ArgumentException("未知设备设置");}
  if(value<min||value>max)throw new ArgumentException("参数超出范围");if(Current.Demo){demo.Settings[key]=value;Changed();return;}
  if(c&&key is "identify" or "compatibility"){string name=key=="identify"?"charging_device_identity_status_default_true":"compatibility_status";await api.Post("mini_power/v1/app/setting/set_"+name,new JsonObject{["device_sn"]=Current.Id,[name]=value});}
  await Command(op,c?[Wire.F(0xa2,(byte)(key=="compatibility"?1-value:value))]:[Wire.U8(0xa2,value)]);
 }
 async Task Custom(JsonObject a){Experimental();var watts=Numbers(a,"watts");bool c=Current.Model=="A2345";if(watts.Length!=(c?5:3)||watts.Sum(x=>(int)x)>(c?250:160))throw new ArgumentException("自定义功率总和超出范围");for(int i=0;i<watts.Length;i++){int limit=c&&i==4?24:c&&i>0?(Prefs.Country=="CN"?120:100):140;if(watts[i]!=0&&(watts[i]<15||watts[i]>limit))throw new ArgumentException("单口功率超出范围");}if(c&&!new byte[]{0,15,24}.Contains(watts[4]))throw new ArgumentException("USB-A 组仅支持 0 / 15 / 24W");int number=I(a,"number",1);if(number<1||number>(c?4:1))throw new ArgumentException("自定义模式编号无效");byte[] profile=new[]{(byte)number,(byte)(B(a,"autoExit")?1:0)}.Concat(watts).ToArray();var f=new List<Field>{c?Wire.F(0xa2,5):Wire.U8(0xa2,2),c?Wire.F(0xa3,profile):Wire.Block(0xa3,profile)};if(c&&a["protocols"] is JsonArray){var flags=Numbers(a,"protocols");if(flags.Length!=4||flags.Any(x=>x>127))throw new ArgumentException("协议选项无效");f.Add(Wire.F(0xa4,flags.SelectMany(x=>new byte[]{x,0,0}).ToArray()));}await Command(0x206,f);if(Current.Demo)demo.Settings["mode"]=c?5:2;}
 async Task Theme(JsonObject a){Require250();Experimental();int kind=I(a,"kind");if(!new[]{0,1,2,3,5}.Contains(kind))throw new ArgumentException("无效主题");var fields=new List<Field>{Wire.F(0xa2,(byte)((B(a,"clockOn")?0x80:0)|kind)),Wire.F(0xa3,kind>=3?BitConverter.GetBytes(uint.Parse(S(a,"themeId"))):[]),Wire.F(0xa4,BitConverter.GetBytes(ParseUInt(S(a,"crc")))),Wire.F(0xa5,BitConverter.GetBytes(0xffffffffu))};string url=kind<3?$"assets/img/a2345/icl_a2345_theme{kind+1}.png":S(a,"url");if(url.Length>1024||kind==3&&Encoding.UTF8.GetByteCount(url)>254)throw new ArgumentException("主题地址太长");fields.Add(Wire.F(kind==5?0xa7:0xa6,Encoding.UTF8.GetBytes(url)));await Command(0x205,fields,kind==5);}
 static uint ParseUInt(string s){if(s.StartsWith("0x"))return Convert.ToUInt32(s[2..],16);return uint.TryParse(s,out var n)?n:uint.TryParse(s,System.Globalization.NumberStyles.HexNumber,null,out n)?n:0;}
 async Task<object?> CloudList(string kind){Require250();if(Current.Demo)return new JsonArray();string path=kind switch{"modes"=>"charging/get_charging_mode_list","themes"=>"style/get_clock_screensavers","pictures"=>"style/get_manual_clock_screensavers",_=>throw new ArgumentException("未知列表")};var body=kind=="themes"?new JsonObject{["product_code"]="A2345"}:kind=="pictures"?new JsonObject{["sn"]=Current.Id}:new JsonObject{["device_sn"]=Current.Id};return await api.Post("mini_power/v1/app/"+path,body);}
 async Task CloudChange(string kind,JsonObject value){Require250();Experimental();if(Current.Demo)return;string path=kind switch{"addMode"=>"charging/add_charging_mode","updateMode"=>"charging/update_charging_mode","deleteMode"=>"charging/delete_charging_mode","deletePicture"=>"style/delete_manual_clock_screensavers",_=>throw new ArgumentException("未知云端操作")};if(kind=="addMode")value["device_sn"]=Current.Id;await api.Post("mini_power/v1/app/"+path,value);}
 async Task<object?> Upload(){if(Current.Model==CuktechProtocol.Model)throw new InvalidOperationException("10 Ultra 不支持安克图片上传");Experimental();if(!Current.Connected)throw new IOException("请先连接充电器");var dialog=new Microsoft.Win32.OpenFileDialog{Filter="图片|*.jpg;*.jpeg;*.png;*.bmp"};if(dialog.ShowDialog()!=true)return false;byte[] jpg=ImageTools.Jpeg(dialog.FileName,Current.Model=="A2687"?240:480,Current.Model=="A2687"?240:200);if(Current.Demo)return true;if(Current.Model=="A2687")await ble.UploadCover(jpg,(uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),p=>Notify?.Invoke(new{type="progress",value=p}));else await api.Upload(jpg,Current.Id);return true;}
 object ReadHistory(int days){days=Math.Clamp(days,1,366);var end=DateTimeOffset.Now;var start=new DateTimeOffset(end.LocalDateTime.Date).AddDays(1-days);var points=history.Read(start,end);return new{kwh=EnergyHistory.Kwh(points),cost=EnergyHistory.Kwh(points)*Prefs.Tariff,currency=Prefs.Currency,daily=points.GroupBy(p=>p.At.LocalDateTime.ToString("yyyy-MM-dd")).Select(g=>new{date=g.Key,kwh=EnergyHistory.Kwh(g)}),samples=points.TakeLast(3000).ToArray()};}
 object Export(string format,int days){var end=DateTimeOffset.Now;var start=new DateTimeOffset(end.LocalDateTime.Date).AddDays(1-Math.Clamp(days,1,366));var points=history.Read(start,end);bool csv=format=="csv";var d=new Microsoft.Win32.SaveFileDialog{FileName="ANKER-"+DateTime.Now.ToString("yyyyMMdd")+(csv?".csv":".json"),Filter=csv?"CSV|*.csv":"JSON|*.json"};if(d.ShowDialog()!=true)return false;if(csv){var sb=new StringBuilder("time,device_id,model,port,power_w\r\n");foreach(var p in points)for(int i=0;i<p.Watts.Length;i++)sb.Append(p.At.ToString("O")).Append(',').Append('"').Append(p.Device.Replace("\"","\"\"")).Append("\",").Append(p.Model).Append(',').Append(i+1).Append(',').Append(p.Watts[i].ToString("G17",System.Globalization.CultureInfo.InvariantCulture)).Append("\r\n");File.WriteAllText(d.FileName,sb.ToString(),new UTF8Encoding(true));}else File.WriteAllText(d.FileName,JsonSerializer.Serialize(new{start,end,tariff=Prefs.Tariff,currency=Prefs.Currency,kwh=EnergyHistory.Kwh(points),samples=points},Store.Json));return true;}
 void UpdatePrefs(JsonObject a){if(a["startWithWindows"]!=null){windowsStartup.Set(B(a,"startWithWindows"));Prefs.StartWithWindows=windowsStartup.Enabled;}if(a["desktopWidgetEnabled"]!=null)Prefs.DesktopWidgetEnabled=B(a,"desktopWidgetEnabled");if(a["desktopWidgetLocked"]!=null)Prefs.DesktopWidgetLocked=B(a,"desktopWidgetLocked");if(a["desktopWidgetTopmost"]!=null)Prefs.DesktopWidgetTopmost=B(a,"desktopWidgetTopmost");if(a["powerRefreshSeconds"]!=null){if(!int.TryParse(S(a,"powerRefreshSeconds"),out int seconds)||seconds<0||seconds>10)throw new ArgumentException("刷新间隔须为程序默认或 1–10 秒");Prefs.PowerRefreshSeconds=seconds;}if(a["allowPortControl"]!=null)Prefs.AllowPortControl=B(a,"allowPortControl");if(a["allowExperimental"]!=null)Prefs.AllowExperimental=B(a,"allowExperimental");if(a["closeToTray"]!=null)Prefs.CloseToTray=B(a,"closeToTray");if(a["language"]!=null)Prefs.Language=S(a,"language")=="en"?"en":"zh";if(a["tariff"]!=null){if(!double.TryParse(S(a,"tariff"),out double n)||!double.IsFinite(n)||n<0||n>10000)throw new ArgumentException("电价无效");Prefs.Tariff=n;}if(a["currency"]!=null)Prefs.Currency=S(a,"currency")[..Math.Min(8,S(a,"currency").Length)];if(a["trayTemplate"]!=null)Prefs.TrayTemplate=S(a,"trayTemplate")[..Math.Min(200,S(a,"trayTemplate").Length)];if(a["ownerId"]!=null)Prefs.OwnerId=S(a,"ownerId");}
 public void Dispose(){disposed=true;sessionRecovery.Cancel();cuktech.Dispose();xiaomi.Dispose();StopCloudRetries();ble.Dispose();cloud.Dispose();api.Dispose();matter.Dispose();}
}
public static class ImageTools {
 public static byte[] Jpeg(string file,int width,int height){var b=new System.Windows.Media.Imaging.BitmapImage();b.BeginInit();b.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;b.UriSource=new Uri(file);b.EndInit();double scale=Math.Max((double)width/b.PixelWidth,(double)height/b.PixelHeight);var scaled=new System.Windows.Media.Imaging.TransformedBitmap(b,new System.Windows.Media.ScaleTransform(scale,scale));var crop=new System.Windows.Media.Imaging.CroppedBitmap(scaled,new Int32Rect((scaled.PixelWidth-width)/2,(scaled.PixelHeight-height)/2,width,height));for(int quality=90;quality>=5;quality-=5){var encoder=new System.Windows.Media.Imaging.JpegBitmapEncoder{QualityLevel=quality};encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(crop));using var stream=new MemoryStream();encoder.Save(stream);if(width!=480||stream.Length<=98304)return stream.ToArray();}throw new IOException("图片无法压缩到设备要求的大小。");}
}

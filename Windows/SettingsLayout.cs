using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

partial class Pulse {
 static FontFamily displayFont=new FontFamily("Segoe UI");
 static double displayScale=1;
 static bool settingsLight;
 static string SettingsInk{get{return settingsLight?"#182333":"#EDF0F5";}}
 static string SettingsMuted{get{return settingsLight?"#4C5D72":"#A9B4C2";}}
 static string SettingsAccent{get{return settingsLight?"#1E4C98":"#A4C3FF";}}
 static string SettingsSelected{get{return settingsLight?"#DFEAFF":"#24334C";}}
 static string SettingsPanel{get{return settingsLight?"#FFFFFF":"#1B2026";}}
 static string SettingsEdge{get{return settingsLight?"#D6DDE7":"#303843";}}
 static string SettingsSurface{get{return settingsLight?"#F9FAFC":"#111418";}}
 static string SettingsSide{get{return settingsLight?"#EFF2F6":"#15191E";}}
 static readonly int[] NavPages={2,6,0,7,4,3,5};
 static readonly string[] NavLabels={"Appearance","General","Providers","Alerts","Schedule","Diagnostics","Updates"};
 static readonly string[] NavHelp={"Choose where the widget sits and what it shows.","Manage sign-in startup and usage refresh.",
  "Manage the profiles used for monitoring.","Control alerts for remaining allowance.","Configure scheduled starts for each agent.",
  "Inspect monitoring and widget placement.","Manage update checks for the Windows app."};
 static readonly string[] NavPaths={"M2,3 H16 V13 H2 Z M5,16 H13 M9,13 V16","M2,4 H16 M2,9 H16 M2,14 H16 M6,2 V6 M12,7 V11 M7,12 V16",
  "M9,3 A3,3 0 1 1 8.9,3 M3,16 A6,5 0 0 1 15,16","M4,13 H14 L13,10 V7 A4,4 0 0 0 5,7 V10 Z M7,15 A2,2 0 0 0 11,15",
  "M9,2 A7,7 0 1 1 8.9,2 M9,5 V9 L12,11","M1,9 H5 L7,4 L10,14 L12,9 H17","M9,2 V12 M5,8 L9,12 L13,8 M3,15 H15"};
 ListBox settingsNav;
 ScrollViewer settingsScroll;
 Border settingsPreview;
 bool selectingSettings,buildingSettings;

 void ApplyDisplayFont(){
  var family=Fonts.SystemFontFamilies.FirstOrDefault(f=>String.Equals(f.Source,opt.fontFamily,StringComparison.OrdinalIgnoreCase));
  displayFont=family??new FontFamily("Segoe UI");
  displayScale=opt.fontScale/100.0;
  FontFamily=displayFont;
  if(settings!=null){settings.FontFamily=displayFont;UpdateSettingsText(settings.Content as DependencyObject);}
 }

 // Refresh text in place, keeping the size slider focused while it changes.
 static void UpdateSettingsText(DependencyObject parent){
  if(parent==null)return;
  var text=parent as TextBlock;
  if(text!=null&&text.Tag is double){
   text.FontFamily=displayFont;text.FontSize=(double)text.Tag*displayScale;
  }
  var input=parent as ComboBox;
  if(input!=null){input.FontFamily=displayFont;input.FontSize=12*displayScale;}
  foreach(object child in LogicalTreeHelper.GetChildren(parent))UpdateSettingsText(child as DependencyObject);
 }

 // The sidebar remains mounted while content is replaced, preserving keyboard navigation.
 void LayoutSettings(){
  if(settings==null||buildingSettings)return;
  buildingSettings=true;
  try{RenderSettings();}
  finally{buildingSettings=false;}
  // Health refresh can detect a Windows theme change while its page is being built.
  if(settings!=null&&settingsLight!=light)
   settings.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(LayoutSettings));
 }

 void RenderSettings(){
  revision++;
  settingsPreview=null;
  if(settingsScroll==null||settingsLight!=light){settingsLight=light;BuildSettingsShell();}
  int navPage=page==1?0:page;
  int index=Array.IndexOf(NavPages,navPage);
  if(index<0)index=0;
  selectingSettings=true;settingsNav.SelectedIndex=index;selectingSettings=false;
  var body=new StackPanel{Margin=new Thickness(18,14,16,16)};
  body.Children.Add(Text(NavLabels[index],23,SettingsInk));
  var description=Note(NavHelp[index]);description.Margin=new Thickness(0,3,0,12);body.Children.Add(description);
  notice=Note(stateWarning??"");notice.Foreground=ColorOf(settingsLight?"#8D4800":"#F2BC83");
  if(page<=1){
   var tabs=new WrapPanel();
   tabs.Children.Add(ActionButton("Codex",()=>{page=0;LayoutSettings();},page==0));
   tabs.Children.Add(ActionButton("Claude",()=>{page=1;LayoutSettings();},page==1));body.Children.Add(tabs);
   Accounts(body,page);
  }else if(page==3)HealthPanel(body);
  else if(page==4)SchedulePanel(body);
  else if(page==5)UpdatesPanel(body);
  else if(page==6)GeneralSettings(body);
  else if(page==7)NotificationSettings(body);
  else AppearanceSettings(body);
  body.Children.Add(notice);
  settingsScroll.Content=body;
  settingsScroll.ScrollToTop();
 }

 void BuildSettingsShell(){
  var w=settings;
  w.SizeToContent=SizeToContent.Manual;
  w.Width=Math.Min(730,SystemParameters.WorkArea.Width-20);
  w.Height=Math.Min(745,SystemParameters.WorkArea.Height-20);
  var shell=new DockPanel();
  var top=new DockPanel{Background=ColorOf(SettingsSide),Height=45,LastChildFill=true};
  var close=IconButton(false);
  ((System.Windows.Shapes.Path)((Grid)close.Content).Children[0]).Stroke=ColorOf(SettingsInk);
  close.Margin=new Thickness(0,0,8,0);close.Click+=(s,e)=>w.Close();DockPanel.SetDock(close,Dock.Right);top.Children.Add(close);
  var mark=new Border{Child=Text("∿",17,SettingsAccent),Width=24,Height=24,Margin=new Thickness(13,0,8,0),CornerRadius=new CornerRadius(5),Background=ColorOf(SettingsSelected)};
  ((TextBlock)mark.Child).TextAlignment=TextAlignment.Center;
  DockPanel.SetDock(mark,Dock.Left);top.Children.Add(mark);
  var title=Text("AgentPulse Settings",13,SettingsInk);
  title.MouseLeftButtonDown+=(s,e)=>w.DragMove();top.Children.Add(title);
  DockPanel.SetDock(top,Dock.Top);shell.Children.Add(top);
  var line=new Border{Height=1,Background=ColorOf(SettingsEdge)};
  DockPanel.SetDock(line,Dock.Top);shell.Children.Add(line);
  settingsNav=new ListBox{Width=w.Width<525?126:153,Background=ColorOf(SettingsSide),BorderThickness=new Thickness(0,0,1,0),
   BorderBrush=ColorOf(SettingsEdge),Padding=new Thickness(7,9,7,6),ItemContainerStyle=NavigationStyle()};
  AutomationProperties.SetName(settingsNav,"Settings pages");
  for(int i=0;i<NavLabels.Length;i++){
   var item=new StackPanel{Orientation=Orientation.Horizontal};
   item.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(NavPaths[i]),Stroke=ColorOf(SettingsAccent),StrokeThickness=1.5,
    Stretch=Stretch.Uniform,Width=13,Height=13,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center});
   item.Children.Add(Text(NavLabels[i],12,SettingsInk));
   AutomationProperties.SetName(item,NavLabels[i]);settingsNav.Items.Add(item);
  }
  settingsNav.SelectionChanged+=(s,e)=>{
   if(selectingSettings||settingsNav.SelectedIndex<0)return;
   page=NavPages[settingsNav.SelectedIndex];LayoutSettings();
  };
  DockPanel.SetDock(settingsNav,Dock.Left);shell.Children.Add(settingsNav);
  settingsScroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
  settingsScroll.Resources[typeof(ScrollBar)]=SettingsScrollStyle();
  shell.Children.Add(settingsScroll);
  w.Content=new Border{Child=shell,Background=ColorOf(SettingsSurface),BorderBrush=ColorOf(SettingsEdge),BorderThickness=new Thickness(1)};
 }

 static Style NavigationStyle(){
  var style=new Style(typeof(ListBoxItem));
  style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(8,7,4,7)));
  var frame=new FrameworkElementFactory(typeof(Border),"Surface");frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
  frame.SetBinding(Border.PaddingProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
  frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
  var template=new ControlTemplate(typeof(ListBoxItem)){VisualTree=frame};
  var hover=new Trigger{Property=UIElement.IsMouseOverProperty,Value=true};hover.Setters.Add(new Setter(Border.BackgroundProperty,ColorOf(SettingsPanel),"Surface"));template.Triggers.Add(hover);
  var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Border.BackgroundProperty,ColorOf(SettingsSelected),"Surface"));template.Triggers.Add(selected);
  style.Setters.Add(new Setter(Control.TemplateProperty,template));
  return style;
 }

 static StackPanel SettingsGroup(StackPanel body,string title){
  var heading=Text(title,13,SettingsInk);heading.Margin=new Thickness(0,6,0,6);body.Children.Add(heading);
  var group=new StackPanel();body.Children.Add(new Border{Child=group,Background=ColorOf(SettingsPanel),BorderThickness=new Thickness(1),
   BorderBrush=ColorOf(SettingsEdge),CornerRadius=new CornerRadius(7),Margin=new Thickness(0,0,0,8)});
  return group;
 }

 static void SettingRow(StackPanel group,string label,FrameworkElement control,string help=null){
  if(group.Children.Count>0)group.Children.Add(new Border{Height=1,Background=ColorOf(SettingsEdge)});
  var row=new DockPanel{Margin=new Thickness(10,5,8,5),MinHeight=28};
  control.VerticalAlignment=VerticalAlignment.Center;control.MaxWidth=285;
  if(control is Control)AutomationProperties.SetName(control,label);
  DockPanel.SetDock(control,Dock.Right);row.Children.Add(control);
  var labels=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,7,0)};
  var heading=Text(label,12,SettingsInk);heading.TextWrapping=TextWrapping.Wrap;labels.Children.Add(heading);
  if(help!=null){var description=Text(help,11,SettingsMuted);description.TextWrapping=TextWrapping.Wrap;description.FontWeight=FontWeights.Normal;labels.Children.Add(description);}
  row.Children.Add(labels);group.Children.Add(row);
 }

 // Retain WPF ComboBox selection and keyboard handling while styling the closed control and popup.
 static Style SettingsScrollStyle(){
  var style=new Style(typeof(ScrollBar));
  style.Setters.Add(new Setter(FrameworkElement.WidthProperty,9.0));
  style.Setters.Add(new Setter(Control.BackgroundProperty,ColorOf(SettingsSurface)));
  style.Setters.Add(new Setter(Control.ForegroundProperty,ColorOf(SettingsEdge)));
  style.Setters.Add(new Setter(Control.TemplateProperty,SettingsScrollTemplate));
  return style;
 }

 static readonly ControlTemplate SettingsScrollTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
 <ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" TargetType=""ScrollBar"">
   <Border Background=""{TemplateBinding Background}"" Padding=""2,0"">
     <Track Name=""PART_Track"" IsDirectionReversed=""True"">
       <Track.DecreaseRepeatButton><RepeatButton Command=""ScrollBar.PageUpCommand"" Opacity=""0"" Focusable=""False""/></Track.DecreaseRepeatButton>
       <Track.IncreaseRepeatButton><RepeatButton Command=""ScrollBar.PageDownCommand"" Opacity=""0"" Focusable=""False""/></Track.IncreaseRepeatButton>
       <Track.Thumb><Thumb Background=""{TemplateBinding Foreground}""><Thumb.Template><ControlTemplate TargetType=""Thumb"">
         <Border Background=""{TemplateBinding Background}"" CornerRadius=""3""/>
       </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
     </Track>
   </Border>
 </ControlTemplate>");

 static readonly ControlTemplate AccentSlider=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
 <ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" TargetType=""Slider"">
   <Grid Background=""Transparent"">
     <Border Background=""{TemplateBinding Background}"" Height=""3"" CornerRadius=""2"" VerticalAlignment=""Center""/>
     <Track Name=""PART_Track"">
       <Track.DecreaseRepeatButton><RepeatButton Command=""Slider.DecreaseLarge"" Background=""{TemplateBinding Foreground}"" Focusable=""False"">
         <RepeatButton.Template><ControlTemplate TargetType=""RepeatButton""><Grid Background=""Transparent""><Border Background=""{TemplateBinding Background}"" Height=""3"" CornerRadius=""2"" VerticalAlignment=""Center""/></Grid></ControlTemplate></RepeatButton.Template>
       </RepeatButton></Track.DecreaseRepeatButton>
       <Track.IncreaseRepeatButton><RepeatButton Command=""Slider.IncreaseLarge"" Opacity=""0"" Focusable=""False""/></Track.IncreaseRepeatButton>
       <Track.Thumb><Thumb Width=""13"" Height=""13"" Background=""{TemplateBinding Foreground}""><Thumb.Template><ControlTemplate TargetType=""Thumb"">
         <Ellipse Fill=""{TemplateBinding Background}""/>
       </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
     </Track>
   </Grid>
 </ControlTemplate>");

 static readonly ControlTemplate ChoiceTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(@"
 <ControlTemplate xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" TargetType=""ComboBox"">
   <Grid>
     <ToggleButton Focusable=""False"" ClickMode=""Press""
       IsChecked=""{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}"">
       <ToggleButton.Template><ControlTemplate TargetType=""ToggleButton"">
         <Border CornerRadius=""5"" Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"">
           <TextBlock Text=""⌄"" Foreground=""{TemplateBinding Foreground}"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
         </Border>
       </ControlTemplate></ToggleButton.Template>
       <ToggleButton.Background><Binding Path=""Background"" RelativeSource=""{RelativeSource TemplatedParent}""/></ToggleButton.Background>
       <ToggleButton.Foreground><Binding Path=""Foreground"" RelativeSource=""{RelativeSource TemplatedParent}""/></ToggleButton.Foreground>
       <ToggleButton.BorderBrush><Binding Path=""BorderBrush"" RelativeSource=""{RelativeSource TemplatedParent}""/></ToggleButton.BorderBrush>
     </ToggleButton>
     <ContentPresenter Margin=""8,4,19,4"" VerticalAlignment=""Center"" IsHitTestVisible=""False""
       Content=""{TemplateBinding SelectionBoxItem}"" ContentTemplate=""{TemplateBinding SelectionBoxItemTemplate}""/>
     <Popup Name=""PART_Popup"" Placement=""Bottom"" IsOpen=""{TemplateBinding IsDropDownOpen}"" AllowsTransparency=""True"">
       <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1""
         MinWidth=""{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}"" CornerRadius=""5"">
         <ScrollViewer MaxHeight=""240"" CanContentScroll=""True""><ItemsPresenter/></ScrollViewer>
       </Border>
     </Popup>
   </Grid>
 </ControlTemplate>");

 static ComboBox SettingsChoice(string[] values,string current,Action<string> apply,double width=112){
  var selector=new ComboBox{ItemsSource=values,SelectedItem=current,Width=width,Padding=new Thickness(4,2,3,2),Foreground=ColorOf(SettingsInk),Background=ColorOf(SettingsSurface),BorderBrush=ColorOf(SettingsEdge),FontFamily=displayFont,FontSize=12*displayScale,Template=ChoiceTemplate};
  selector.ItemContainerStyle=new Style(typeof(ComboBoxItem));
  selector.ItemContainerStyle.Setters.Add(new Setter(Control.ForegroundProperty,ColorOf(SettingsInk)));
  selector.ItemContainerStyle.Setters.Add(new Setter(Control.BackgroundProperty,ColorOf(SettingsSurface)));
  selector.SelectionChanged+=(s,e)=>{var selected=selector.SelectedItem as string;if(selected!=null)apply(selected);};
  return selector;
 }

 static CheckBox Switch(bool enabled,Action<bool> apply){
  var check=new CheckBox{IsChecked=enabled,Width=33,Height=20};
  var track=new FrameworkElementFactory(typeof(Border),"Track");
  track.SetValue(Border.BackgroundProperty,ColorOf(SettingsEdge));
  track.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
  var thumb=new FrameworkElementFactory(typeof(Border),"Thumb");
  thumb.SetValue(Border.BackgroundProperty,ColorOf(SettingsMuted));thumb.SetValue(Border.CornerRadiusProperty,new CornerRadius(7));
  thumb.SetValue(FrameworkElement.WidthProperty,13.0);thumb.SetValue(FrameworkElement.HeightProperty,13.0);
  thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Left);
  thumb.SetValue(FrameworkElement.MarginProperty,new Thickness(3,0,3,0));
  track.AppendChild(thumb);
  var template=new ControlTemplate(typeof(CheckBox)){VisualTree=track};
  var on=new Trigger{Property=ToggleButton.IsCheckedProperty,Value=true};
  on.Setters.Add(new Setter(Border.BackgroundProperty,ColorOf(settingsLight?"#366AC4":"#8DB5FF"),"Track"));
  on.Setters.Add(new Setter(Border.BackgroundProperty,ColorOf(settingsLight?"#FFFFFF":"#15233A"),"Thumb"));
  on.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Right,"Thumb"));
  template.Triggers.Add(on);check.Template=template;
  check.Checked+=(s,e)=>apply(true);check.Unchecked+=(s,e)=>apply(false);return check;
 }

 // Slider writes are debounced during a drag and committed when the control loses focus.
 void SettingsSlider(StackPanel group,string title,int min,int max,int value,string suffix,Action<int> apply,Action saved=null){
  var row=new StackPanel{Orientation=Orientation.Horizontal};
  var slider=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,Width=100,Height=20,VerticalAlignment=VerticalAlignment.Center,Template=AccentSlider,Foreground=ColorOf(SettingsAccent),Background=ColorOf(SettingsEdge)};
  AutomationProperties.SetName(slider,title);
  var output=Text(value+suffix,11,SettingsMuted);output.Width=56;output.TextAlignment=TextAlignment.Right;
  row.Children.Add(slider);row.Children.Add(output);
  var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
  Action commit=()=>{timer.Stop();SavePlacementOptions();if(saved!=null)saved();};
  timer.Tick+=(s,e)=>commit();
  slider.LostKeyboardFocus+=(s,e)=>{if(timer.IsEnabled)commit();};
  slider.Unloaded+=(s,e)=>{if(timer.IsEnabled){timer.Stop();SavePlacementOptions();}};
  slider.ValueChanged+=(s,e)=>{int n=(int)e.NewValue;apply(n);output.Text=n+suffix;timer.Stop();timer.Start();};
  SettingRow(group,title,row);
 }

 void GeneralSettings(StackPanel body){
  var startup=SettingsGroup(body,"Startup");
  var access="\""+typeof(Pulse).Assembly.Location+"\"";
  var current=Registry.GetValue(@"HKEY_CURRENT_USER\"+runKey,"AgentPulse",null);
  SettingRow(startup,"Start with Windows",Switch(Object.Equals(current,access),enabled=>{
   try{using(var key=Registry.CurrentUser.CreateSubKey(runKey)){
    var stored=key.GetValue("AgentPulse");
    if(stored!=null&&!Object.Equals(stored,access))throw new InvalidOperationException("A different AgentPulse startup path is registered.");
    if(enabled)key.SetValue("AgentPulse",access);else key.DeleteValue("AgentPulse",false);
   }}catch(Exception ex){LayoutSettings();notice.Text=ex is InvalidOperationException?ex.Message:"Could not change Windows startup.";}
  }),"Open AgentPulse when you sign in.");
  var refresh=SettingsGroup(body,"Usage refresh");
  string interval=minutes+" min";
  var intervals=new[]{"1 min","5 min","10 min","15 min",interval}.Distinct().ToArray();
  SettingRow(refresh,"Codex refresh interval",SettingsChoice(intervals,interval,value=>{minutes=int.Parse(value.Split(' ')[0]);next=0;Save();}),"Claude refreshes every 3 minutes.");
  var signIn=SettingsGroup(body,"Claude sign-in");
  SettingRow(signIn,"Renew an expired sign-in automatically",Switch(opt.renewClaude,v=>{opt.renewClaude=v;SavePlacementOptions();}),
   "Sends one small message through Claude Code, only while a 5-hour window is already running. Otherwise AgentPulse shows a Renew sign-in button.");
 }

 void NotificationSettings(StackPanel body){
  var group=SettingsGroup(body,"Usage alerts");
  SettingRow(group,"Desktop notifications",Switch(alerts,v=>{alerts=v;Save();}));
  string limit=threshold+"% left";
  var limits=new[]{"5% left","10% left","15% left","25% left",limit}.Distinct().ToArray();
  SettingRow(group,"Low allowance",SettingsChoice(limits,limit,v=>{threshold=int.Parse(v.Split('%')[0]);Save();RefreshAppearance();LayoutSettings();}));
  SettingRow(group,"Custom low allowance",WidgetNumber("Low allowance percent",threshold,1,99,v=>{threshold=v;Save();RefreshAppearance();LayoutSettings();}),"Percent left. Used for the warning color, the warning icon, the background and the default alert.");
  WidgetFillSettings(body);
  AlertRulesSettings(body);
 }

 void AppearanceSettings(StackPanel body){
  settingsPreview=new Border{Background=ColorOf(light?"#F3F3F3":"#202020"),BorderBrush=ColorOf(SettingsEdge),BorderThickness=new Thickness(1),
   CornerRadius=new CornerRadius(6),Padding=new Thickness(5),Margin=new Thickness(0,0,0,4),HorizontalAlignment=HorizontalAlignment.Left,ClipToBounds=true};
  body.Children.Add(settingsPreview);
  var caption=Text("Live preview",11,SettingsMuted);caption.FontWeight=FontWeights.Normal;caption.Margin=new Thickness(0,0,0,8);body.Children.Add(caption);
  var placement=SettingsGroup(body,"Placement");
  SettingRow(placement,"Position",SettingsChoice(new[]{"Floating","Taskbar"},Floating?"Floating":"Taskbar",v=>{ChangePlacement(v.ToLowerInvariant());LayoutSettings();}));
  SettingsSlider(placement,"Size",24,112,opt.widget.maxHeight," px",v=>{opt.widget.maxHeight=v;tileKeys=new string[2];Draw();Place();});
  if(Floating){
   SettingsSlider(placement,"Width",220,720,opt.floatingWidth," px",v=>{opt.floatingWidth=v;Place();RefreshSettingsPreview();});
   SettingsSlider(placement,"Background opacity",45,100,opt.floatingOpacity,"%",v=>{opt.floatingOpacity=v;RefreshWidgetSurface();Place();RefreshSettingsPreview();});
   SettingRow(placement,"Always on top",Switch(opt.floatingTopmost,v=>{opt.floatingTopmost=v;SavePlacementOptions();Place();}));
   SettingRow(placement,"Lock position and size",Switch(opt.widget.locked,v=>{opt.widget.locked=v;RefreshWidgetSurface();RefreshAppearance();}));
   SettingRow(placement,"Floating position",ActionButton("Reset position",()=>{opt.floatingX=opt.floatingY=null;SavePlacementOptions();Place();}));
  }else{
   var styles=new[]{"Auto","Compact","Medium","Custom"};
   SettingRow(placement,"Taskbar width",SettingsChoice(styles,styles.First(x=>x.ToLowerInvariant()==opt.strip),v=>{opt.strip=v.ToLowerInvariant();SavePlacementOptions();Place();LayoutSettings();}),"Auto uses only the free space the text needs.");
   if(opt.strip=="custom")SettingsSlider(placement,"Preferred width",320,720,opt.taskbarWidth," px",v=>{opt.taskbarWidth=v;Place();RefreshSettingsPreview();});
   string opacity=Math.Round(taskbarOpacity*100)+"%";
   SettingRow(placement,"Taskbar opacity",SettingsChoice(new[]{"70%","85%","95%","100%",opacity}.Distinct().ToArray(),opacity,v=>{Opacity=taskbarOpacity=int.Parse(v.TrimEnd('%'))/100.0;Save();}));
  }
  SettingRow(placement,"Show details on hover",Switch(opt.widget.hover,v=>{opt.widget.hover=v;RefreshAppearance();}));
  WidgetLayoutSettings(body);
  RefreshSettingsPreview();
 }

 void UpdateDisplayFont(){
  ApplyDisplayFont();
  tileKeys=new string[2];Draw();Place();
 }

 // Draw the preview from current readings and preferences without resizing the desktop widget.
 void RefreshSettingsPreview(){
  if(settingsPreview==null||page!=2)return;
  var row=new StackPanel{Orientation=Orientation.Horizontal};
  double width=Math.Min(settings.Width-203,Floating?opt.floatingWidth:opt.strip=="custom"?opt.taskbarWidth:opt.strip=="compact"?220:325);
  width=Math.Max(155,width);settingsPreview.Width=width;
  double column=Math.Max(40,(width-12)/Math.Max(1,VisibleAgentCount)-37);
  foreach(int j in AgentOrder()){
   if(!VisibleAgent(j))continue;
   if(row.Children.Count>0)row.Children.Add(new Border{Width=1,Height=19,Margin=new Thickness(4,0,4,0),Background=ColorOf(SettingsEdge)});
   row.Children.Add(WidgetTile(j,column+26,Floating?112:Math.Max(34,Math.Min(48,widgetShellHeight)),true));
  }
  if(Floating)row.Opacity=.65+.35*opt.floatingOpacity/100.0;
  settingsPreview.Child=row;
 }
}

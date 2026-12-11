using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Text.Json.Nodes;
using Windows.UI.ViewManagement;
namespace Coneale.Tasks;
public sealed partial class MainWindow : Window
{
    private WorkspaceClient? client;
    private List<JsonObject> tasks=[];
    private JsonObject details=new();
    private List<string> labels=[];
    private string renderedState="";
    private Dictionary<string,string> legacyLabels=new();
    private string view="Inbox";
    private bool busy;
    private readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(15)};
    public MainWindow()
    {
        InitializeComponent();
        try { SystemBackdrop=new MicaBackdrop(); } catch {}
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1180,780));
        timer.Tick+=async (_,_)=>{if(!busy&&client!=null&&view!="Settings"&&Detail.Visibility!=Visibility.Visible)await Run(Refresh);};
        Root.Loaded+=async (_,_)=>{var saved=await DeviceStorage.Load();if(saved!=null)await Run(()=>Pair(saved));};
        Closed+=(_,_)=>{timer.Stop();client?.Dispose();};
    }
    private static string S(JsonNode? n,string key)=>n?[key]?.ToString()??"";
    private static TextBlock Text(string text,double size=14)=>new(){Text=text,FontSize=size,TextWrapping=TextWrapping.Wrap};
    private Button Action(string title,Func<Task> action)
    {
        var button=new Button{Content=title};
        button.Click+=async (_,_)=>await Run(action);return button;
    }
    private void Error(string message){Notice.Title="Coneale Tasks";Notice.Message=message;Notice.Severity=InfoBarSeverity.Warning;Notice.IsOpen=true;}
    private async Task Run(Func<Task> action)
    {
        if(busy)return;busy=true;Progress.Visibility=Visibility.Visible;ConnectButton.IsEnabled=false;Notice.IsOpen=false;
        try{await action();}catch(ArgumentException){Error("Check the workspace URL, device key or task fields.");}
        catch(HttpRequestException e){Error(e.StatusCode is {} code?$"Workspace request failed ({(int)code}). Verify the device grant and backend version.":"Could not reach your workspace.");}
        catch(Exception){Error("The operation failed. Try again.");}
        finally{busy=false;Progress.Visibility=Visibility.Collapsed;ConnectButton.IsEnabled=true;}
    }
    private async void Connect_Click(object sender,RoutedEventArgs e)=>await Run(()=>Pair(Connection.Parse(Server.Text,DeviceKey.Password)));
    private async Task Pair(Connection connection)
    {
        using var probe=new WorkspaceClient(connection);await probe.Tasks();
        await DeviceStorage.Save(connection);client?.Dispose();client=new WorkspaceClient(connection);DeviceKey.Password="";
        Pairing.Visibility=Visibility.Collapsed;Nav.Visibility=Visibility.Visible;Nav.SelectedItem=Nav.MenuItems[0];await Refresh();timer.Start();
    }
    private async Task Refresh()
    {
        if(client==null)return;var next=await client.Tasks();var info=(await client.Request("/api/organization/details"))!.AsObject();
        var lists=(await client.Request("/api/organization/lists"))!.AsArray();
        var state=System.Text.Json.JsonSerializer.Serialize(next)+info.ToJsonString()+lists.ToJsonString();
        if(state==renderedState){Status.Text=$"{tasks.Count} tasks · Synced {DateTime.Now:t}";return;}
        renderedState=state;tasks=next;details=info;
        legacyLabels=lists.OfType<JsonObject>().ToDictionary(x=>S(x,"id"),x=>S(x,"name"));
        var nextLabels=lists.Select(x=>S(x,"name")).Concat(details.SelectMany(x=>(x.Value?["labels"] as JsonArray??new JsonArray()).Select(v=>v?.ToString()??""))).Where(x=>x!=""&&x!="General").Distinct().Order().ToList();
        if(!labels.SequenceEqual(nextLabels)){
        labels=nextLabels;
        foreach(var item in Nav.MenuItems.OfType<NavigationViewItem>().Where(x=>x.Tag?.ToString()?.StartsWith("label:")==true).ToArray())Nav.MenuItems.Remove(item);
        foreach(var label in labels)Nav.MenuItems.Add(new NavigationViewItem{Content=label,Tag="label:"+label,Icon=new FontIcon{Glyph="\uE8EC"}});
        if(view.StartsWith("label:"))Nav.SelectedItem=Nav.MenuItems.OfType<NavigationViewItem>().FirstOrDefault(x=>x.Tag?.ToString()==view)??Nav.MenuItems[0];
        }
        Render();Status.Text=$"{tasks.Count} tasks · Synced {DateTime.Now:t}";
    }
    private async void NavigationChanged(NavigationView sender,NavigationViewSelectionChangedEventArgs args)
    {
        if(client==null)return;
        view=args.IsSettingsSelected?"Settings":(args.SelectedItem as NavigationViewItem)?.Tag?.ToString()??"Inbox";
        Heading.Text=view.StartsWith("label:")?view[6..]:view;
        Detail.Visibility=Visibility.Collapsed;
        Board.Visibility=view=="Settings"?Visibility.Collapsed:Visibility.Visible;
        TaskToolbar.Visibility=Board.Visibility;SettingsView.Visibility=view=="Settings"?Visibility.Visible:Visibility.Collapsed;
        if(view=="Settings")await Run(RenderSettings);else Render();
    }
    private void SearchChanged(object sender,TextChangedEventArgs e){if(client!=null)Render();}
    private async void Refresh_Click(object sender,RoutedEventArgs e)=>await Run(Refresh);
    private async void Sync_Click(object sender,RoutedEventArgs e)=>await Run(async()=>{await client!.Request("/api/beeper/sync",HttpMethod.Post);await Refresh();});
    private IEnumerable<JsonObject> VisibleTasks()
    {
        var today=DateTime.Now.ToString("yyyy-MM-dd");
        return tasks.Where(t=>{
            var state=S(t,"status");var due=S(t,"deadline");var title=S(t,"title");var data=details[S(t,"id")];
            bool match=view switch{"Completed"=>state=="COMPLETED","AI review"=>state=="VERIFY","My Day"=>state=="PENDING"&&due==today,"Important"=>state=="PENDING"&&S(t,"priority")=="HIGH","Planned"=>state=="PENDING"&&due!="",_=>state=="PENDING"};
            if(view.StartsWith("label:"))match&=((data?["labels"] as JsonArray)?.Any(l=>l?.ToString()==view[6..])==true||legacyLabels.GetValueOrDefault(S(data,"listId"))==view[6..]);
            return match&&(title+" "+S(data,"description")).Contains(Search.Text,StringComparison.OrdinalIgnoreCase);
        });
    }
    private void Render()
    {
        if(view=="Settings")return;Rows.Children.Clear();
        foreach(var task in VisibleTasks())
        {
            var line=new Grid{ColumnSpacing=8};line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            var state=S(task,"status");var check=new CheckBox{IsChecked=state=="COMPLETED",IsEnabled=state=="PENDING",VerticalAlignment=VerticalAlignment.Center,MinWidth=28,Padding=new Thickness(0)};
            check.Click+=async (_,_)=>await Run(async()=>{await Transition(task,"COMPLETED");});
            line.Children.Add(check);
            var summary=new StackPanel{Spacing=4};summary.Children.Add(Text(S(task,"title"),16));summary.Children.Add(Text(string.Join(" · ",new[]{S(task,"deadline"),S(task,"priority")}.Where(s=>s!="")),12));
            var open=Action("",()=>ShowDetails(task));open.Content=summary;open.HorizontalAlignment=HorizontalAlignment.Stretch;open.HorizontalContentAlignment=HorizontalAlignment.Left;Grid.SetColumn(open,1);line.Children.Add(open);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};if(state=="VERIFY"){actions.Children.Add(Action("Yes, completed",()=>Transition(task,"COMPLETED")));actions.Children.Add(Action("Not done",()=>Transition(task,"PENDING")));}actions.Children.Add(Action("⋯",()=>ShowDetails(task)));Grid.SetColumn(actions,2);line.Children.Add(actions);
            var card=new Border{CornerRadius=new CornerRadius(10),Padding=new Thickness(8),Child=line,BorderThickness=new Thickness(1),BorderBrush=new SolidColorBrush(Windows.UI.Color.FromArgb(45,128,128,128))};Rows.Children.Add(card);
        }
        if(Rows.Children.Count==0)Rows.Children.Add(Text("No tasks match this view.",16));
    }
    private async Task Transition(JsonObject task,string to)
    {
        await client!.Request("/api/tasks/"+S(task,"id")+"/transition",HttpMethod.Post,new JsonObject{["from"]=S(task,"status"),["to"]=to});
        Detail.Visibility=Visibility.Collapsed;await Refresh();
    }
    private async Task ShowDetails(JsonObject task)
    {
        var id=S(task,"id");var data=details[id];Details.Children.Clear();Detail.Visibility=Visibility.Visible;
        Details.Children.Add(Action("Close details",()=>{Detail.Visibility=Visibility.Collapsed;return Task.CompletedTask;}));
        Details.Children.Add(Text(S(task,"title"),24));Details.Children.Add(Text(S(task,"deadline")));Details.Children.Add(Text(S(data,"description")));Details.Children.Add(Text(S(data,"notes")));
        Details.Children.Add(Action("Edit task",()=>Edit(task)));
        if(S(task,"status")=="VERIFY"){Details.Children.Add(Action("Yes, completed",()=>Transition(task,"COMPLETED")));Details.Children.Add(Action("Not done",()=>Transition(task,"PENDING")));}
        Details.Children.Add(Action("Delete",async()=>{if(await Confirm("Delete this task?")){await client!.Request("/api/tasks/"+id,HttpMethod.Delete);Detail.Visibility=Visibility.Collapsed;await Refresh();}}));
        var evidence=(await client!.Request("/api/tasks/"+id+"/citations"))!.AsArray();
        if(evidence.Count>0)Details.Children.Add(Text("Original messages",18));
        foreach(var item in evidence){Details.Children.Add(Text(item?["outgoing"]?.GetValue<bool>()==true?"You (sent)":S(item,"senderName")));Details.Children.Add(Text(S(item,"text")));Details.Children.Add(Text("Message ID: "+S(item,"eventId"),12));}
        var sources=(await client.Request("/api/tasks/"+id+"/sources"))!.AsArray();
        foreach(var source in sources){var ignored=source?["ignored"]?.GetValue<bool>()==true;Details.Children.Add(Text(S(source,"label")));Details.Children.Add(Action(ignored?"Unmute source":"Mute source",async()=>{await client.Request("/api/tasks/"+id+"/sources",HttpMethod.Post,new JsonObject{["source"]=S(source,"id"),["ignored"]=!ignored});await ShowDetails(task);}));}
    }
    private async Task<bool> Confirm(string title)=>await new ContentDialog{Title=title,PrimaryButtonText="Confirm",CloseButtonText="Cancel",XamlRoot=Root.XamlRoot}.ShowAsync()==ContentDialogResult.Primary;
    private async void New_Click(object sender,RoutedEventArgs e)=>await Run(()=>Edit(null));
    private async Task Edit(JsonObject? task)
    {
        var id=S(task,"id");var data=(details[id]?.DeepClone() as JsonObject)??new JsonObject{["listId"]="general",["labels"]=new JsonArray(),["subtasks"]=new JsonArray(),["zone"]=TimeZoneInfo.TryConvertWindowsIdToIanaId(TimeZoneInfo.Local.Id,out var zone)?zone:"UTC"};
        var title=new TextBox{Header="Title",Text=S(task,"title")};
        var due=new TextBox{Header="Deadline (YYYY-MM-DD)",Text=S(task,"deadline")};
        var desc=new TextBox{Header="Description",Text=S(data,"description"),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
        var notes=new TextBox{Header="Notes",Text=S(data,"notes"),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};
        var label=new TextBox{Header="Labels (comma separated)",Text=string.Join(", ",(data["labels"] as JsonArray??new JsonArray()).Select(x=>x?.ToString()))};
        var priority=new ComboBox{Header="Priority",ItemsSource=new[]{"LOW","NORMAL","HIGH"},SelectedItem=S(task,"priority")==""?"NORMAL":S(task,"priority")};
        var panel=new StackPanel{Spacing=10};foreach(var item in new FrameworkElement[]{title,due,priority,label,desc,notes})panel.Children.Add(item);
        var dialog=new ContentDialog{Title=task==null?"New task":"Edit task",Content=new ScrollViewer{Content=panel,MaxHeight=500},PrimaryButtonText="Save",CloseButtonText="Cancel",XamlRoot=Root.XamlRoot};
        if(await dialog.ShowAsync()!=ContentDialogResult.Primary)return;
        if(string.IsNullOrWhiteSpace(title.Text)||(!string.IsNullOrWhiteSpace(due.Text)&&!DateOnly.TryParseExact(due.Text,"yyyy-MM-dd",out _)))throw new ArgumentException();
        data["description"]=desc.Text;data["notes"]=notes.Text;data["labels"]=new JsonArray(label.Text.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct().Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray());
        var payload=new JsonObject{["title"]=title.Text.Trim(),["deadline"]=string.IsNullOrWhiteSpace(due.Text)?null:JsonValue.Create(due.Text),["priority"]=priority.SelectedItem?.ToString()??"NORMAL",["details"]=data};
        if(task==null)await client!.Request("/api/tasks",HttpMethod.Post,payload);else await client!.Request("/api/tasks/"+id,HttpMethod.Put,payload);
        Detail.Visibility=Visibility.Collapsed;await Refresh();
    }
    private async Task RenderSettings()
    {
        SettingsRows.Children.Clear();SettingsRows.Children.Add(Text("Workspace connection",20));SettingsRows.Children.Add(Text(client!.Connection.Server));
        SettingsRows.Children.Add(Action("Disconnect device",async()=>{if(await Confirm("Disconnect this device?")){timer.Stop();DeviceStorage.Clear();client?.Dispose();client=null;tasks=[];details=new();renderedState="";Rows.Children.Clear();Details.Children.Clear();Nav.Visibility=Visibility.Collapsed;Pairing.Visibility=Visibility.Visible;}}));
        SettingsRows.Children.Add(Text("Synchronization",20));
        var schedule=(await client.Request("/api/sync-settings"))!.AsObject();
        var enabled=new ToggleSwitch{Header="Automatic message sync",IsOn=schedule["enabled"]?.GetValue<bool>()==true};
        var interval=new ComboBox{Header="Interval (minutes)",ItemsSource=new[]{15,30,60,180,360,720,1440},SelectedItem=schedule["minutes"]?.GetValue<int>()??360};
        SettingsRows.Children.Add(enabled);SettingsRows.Children.Add(interval);
        SettingsRows.Children.Add(Action("Save synchronization",async()=>{await client.Request("/api/sync-settings",HttpMethod.Put,new JsonObject{["enabled"]=enabled.IsOn,["minutes"]=(int)(interval.SelectedItem??360)});await RenderSettings();}));
        SettingsRows.Children.Add(Action("Retry failed imports",async()=>{await client.Request("/api/sync-settings/retry-failed",HttpMethod.Post);}));
        SettingsRows.Children.Add(Text("Task memory",20));
        var memory=(await client.Request("/api/task-memory"))!.AsObject();var draft=new TextBox{Text=S(memory,"instructions"),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=180,MaxLength=12000};
        SettingsRows.Children.Add(draft);SettingsRows.Children.Add(Action("Save instructions",async()=>{await client.Request("/api/task-memory",HttpMethod.Put,new JsonObject{["instructions"]=draft.Text,["expectedRevision"]=memory["revision"]!.DeepClone()});await RenderSettings();}));
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MlbbOverlay.Views;
class Review {
 [STAThread] static int Main() {
 var app=new Application();app.Resources["QuietButton"]=new Style(typeof(Button));
 foreach(var k in new[]{"BgBrush","AccentBrush","TextBrush"})app.Resources[k]= Brushes.Gray;
 var w=new Window{Width=780,Height=480};app.Startup+=async (_,_)=>{
 try {var intro=new StudioIntro();w.Content=intro;w.Show();
 if(SystemParameters.ClientAreaAnimation){
 await Task.Delay(670);var a=(TextBlock)intro.FindName("StudioTitle");var b=(TextBlock)intro.FindName("AppTitle");
 if(a.Opacity<.9||b.Opacity>.01)throw new Exception("Studio phase");await Task.Delay(1300);
 if(b.Opacity<.9||a.Opacity>.01)throw new Exception("App phase");Console.WriteLine("Both phases passed");}
 await intro.Finished.WaitAsync(TimeSpan.FromSeconds(5));if(intro.IsVisible)throw new Exception("completion");
 var next=new StudioIntro();w.Content=next;await Task.Delay(100);((Button)next.FindName("SkipButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(!next.Finished.IsCompleted||next.IsVisible)throw new Exception("skip");
 Console.WriteLine("Completion and skip passed");app.Shutdown();}catch(Exception ex){Console.Error.WriteLine(ex);app.Shutdown(1);}
 };return app.Run();}
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Printing;

namespace B3D.SmartPrint;

public sealed class B3DPrintPreview : UserControl
{
    readonly B3DPrintJob job;
    readonly B3DBambuCarrier? carrier;
    readonly Canvas canvas=new(){ClipToBounds=true,Background=Brushes.Transparent};
    readonly Slider step=new(){Minimum=0,TickFrequency=1,IsSnapToTickEnabled=true};
    readonly Slider layer=new(){Minimum=0,TickFrequency=1,IsSnapToTickEnabled=true};
    readonly Slider angle=new(){Minimum=0,Maximum=360,Value=35};
    readonly Slider elevation=new(){Minimum=0,Maximum=90,Value=30};
    readonly Slider zoom=new(){Minimum=0.05,Maximum=10,Value=1};
    readonly CheckBox showTravel=new(){Content="Presuny",IsChecked=true,Foreground=Brushes.LightGray,Margin=new Thickness(12,4,12,4)};
    readonly CheckBox allLayers=new(){Content="Predchádzajúce vrstvy",IsChecked=true,Foreground=Brushes.LightGray,Margin=new Thickness(12,4,12,4)};
    readonly TextBlock info=new(){Foreground=Brushes.White,Margin=new Thickness(8),TextWrapping=TextWrapping.Wrap};
    readonly TextBox codeContext=new(){IsReadOnly=true,FontFamily=new FontFamily("Consolas"),FontSize=12,
        Background=new SolidColorBrush(Color.FromRgb(18,30,45)),Foreground=Brushes.LightGray,Height=88,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    readonly ComboBox playbackSpeed=new(){Width=85,SelectedIndex=1};
    readonly Button play=new(){Content="▶ Prehrať",Margin=new Thickness(4)};
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(40)};
    readonly Stopwatch watch=new();
    readonly double[] times;
    readonly string[] lines;
    readonly Dictionary<int,int> layerEnds;
    Point[] froms=Array.Empty<Point>(),tos=Array.Empty<Point>();
    double minX,maxX,minY,maxY,lastAngle=double.NaN,lastElevation=double.NaN,playStart;
    bool updating,playing;
    Point? dragPoint;Vector pan;

    public B3DPrintPreview(B3DPrintJob value,B3DBambuCarrier? bambuCarrier=null)
    {
        job=value;carrier=bambuCarrier;
        Background=new SolidColorBrush(Color.FromRgb(13,22,35));
        lines=job.Gcode.Split('\n');times=new double[job.Moves.Count+1];
        for(int i=0;i<job.Moves.Count;i++)times[i+1]=times[i]+job.Moves[i].DurationSeconds;
        layerEnds=job.Moves.Where(m=>m.LayerIndex>=0&&m.Kind==B3DMotionKind.Extrude)
            .GroupBy(m=>m.LayerIndex).ToDictionary(g=>g.Key,g=>g.Max(m=>m.Index)+1);
        step.Maximum=job.Moves.Count;layer.Maximum=Math.Max(0,layerEnds.Keys.DefaultIfEmpty(0).Max());
        var root=new DockPanel();Content=root;var controls=new StackPanel{Margin=new Thickness(6)};
        DockPanel.SetDock(controls,Dock.Top);root.Children.Add(controls);
        var state=new TextBlock{Text=job.ExportAllowed?"Kontroly zadaného profilu prešli • "+job.Profile.Name+(carrier is null?"":"\nNáhľad: vložené B3D dráhy. Štart/AMS a ukončenie Studio nie sú simulované. Obrázky a odhady v 3MF sú referenčné."):
            "Export odmietnutý: "+string.Join(", ",job.Issues.Where(i=>i.Blocking).Select(i=>i.Code)),
            Foreground=job.ExportAllowed?Brushes.LightGreen:Brushes.LightSalmon,TextWrapping=TextWrapping.Wrap};
        controls.Children.Add(state);
        controls.Children.Add(new TextBlock{Text=$"Trvanie pohybov {job.Seconds/60:0.0} min • {job.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).Sum(m=>m.FilamentDelta)/1000:0.00} m filamentu • bez ohrevu a zrýchľovania",
            Foreground=Brushes.LightGray,TextWrapping=TextWrapping.Wrap});
        var buttons=new WrapPanel();controls.Children.Add(buttons);buttons.Children.Add(play);
        foreach(var speed in new[]{"1×","5×","20×","100×"})playbackSpeed.Items.Add(speed);
        buttons.Children.Add(playbackSpeed);buttons.Children.Add(showTravel);buttons.Children.Add(allLayers);
        var export=new Button{Content="Exportovať G-code…",IsEnabled=job.ExportAllowed,Margin=new Thickness(6),Padding=new Thickness(8)};
        export.Click+=(_,_)=>Export();buttons.Children.Add(export);
        var problem=new Button{Content="Prvý problém",Margin=new Thickness(4),IsEnabled=job.Issues.Any(i=>i.MoveIndex>=0)};
        problem.Click+=(_,_)=>{Pause();step.Value=job.Issues.First(i=>i.MoveIndex>=0).MoveIndex+1;};buttons.Children.Add(problem);
        var fit=new Button{Content="Prispôsobiť pohľad",Margin=new Thickness(4)};
        fit.Click+=(_,_)=>{pan=new Vector();zoom.Value=1;Draw();};buttons.Children.Add(fit);
        controls.Children.Add(info);
        controls.Children.Add(new TextBlock{Text="Priebeh po jednotlivých pohyboch",Foreground=Brushes.LightGray});controls.Children.Add(step);
        var legend=new WrapPanel();
        foreach(var item in new[]{("Vonkajšia stena",Brushes.DeepSkyBlue),("Vnútorná stena",Brushes.Turquoise),("Plná výplň",Brushes.Orange),("Výplň",Brushes.LightGreen),("Presun",Brushes.SlateGray)})
            legend.Children.Add(new TextBlock{Text=item.Item1,Foreground=item.Item2,Margin=new Thickness(6,2,6,2)});
        controls.Children.Add(legend);
        var camera=new Grid();for(int i=0;i<3;i++)camera.ColumnDefinitions.Add(new ColumnDefinition());controls.Children.Add(camera);
        void CameraControl(string text,Slider slider,int column)
        {var panel=new StackPanel();panel.Children.Add(new TextBlock{Text=text,Foreground=Brushes.LightGray});panel.Children.Add(slider);Grid.SetColumn(panel,column);camera.Children.Add(panel);}
        CameraControl("Otočenie",angle,0);CameraControl("Elevácia",elevation,1);CameraControl("Priblíženie",zoom,2);
        var details=new Expander{Header="G-code • aktuálny pohyb",Foreground=Brushes.LightGray,Content=codeContext};DockPanel.SetDock(details,Dock.Bottom);root.Children.Add(details);
        var scene=new Grid();scene.ColumnDefinitions.Add(new ColumnDefinition());scene.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(36)});
        layer.Orientation=Orientation.Vertical;layer.Width=32;Grid.SetColumn(layer,1);scene.Children.Add(canvas);scene.Children.Add(layer);root.Children.Add(scene);
        step.PreviewMouseDown+=(_,_)=>Pause();step.PreviewKeyDown+=(_,_)=>Pause();
        step.ValueChanged+=(_,_)=>{SyncLayer();Draw();};
        layer.ValueChanged+=(_,_)=>{if(updating)return;Pause();if(layerEnds.TryGetValue((int)layer.Value,out var end))step.Value=end;};
        angle.ValueChanged+=(_,_)=>Draw();elevation.ValueChanged+=(_,_)=>Draw();zoom.ValueChanged+=(_,_)=>Draw();
        showTravel.Checked+=(_,_)=>Draw();showTravel.Unchecked+=(_,_)=>Draw();allLayers.Checked+=(_,_)=>Draw();allLayers.Unchecked+=(_,_)=>Draw();
        canvas.MouseLeftButtonDown+=(_,e)=>{dragPoint=e.GetPosition(canvas);canvas.CaptureMouse();};
        canvas.MouseMove+=(_,e)=>{if(dragPoint is not Point before)return;var now=e.GetPosition(canvas);pan+=now-before;dragPoint=now;Draw();};
        canvas.MouseLeftButtonUp+=(_,_)=>{dragPoint=null;canvas.ReleaseMouseCapture();};
        canvas.MouseWheel+=(_,e)=>{zoom.Value=Math.Clamp(zoom.Value*(e.Delta>0?1.15:1/1.15),zoom.Minimum,zoom.Maximum);e.Handled=true;};
        canvas.SizeChanged+=(_,_)=>Draw();Loaded+=(_,_)=>{step.Value=job.Moves.Count;Draw();};
        play.Click+=(_,_)=>{if(playing)Pause();else Start();};timer.Tick+=(_,_)=>Tick();
        playbackSpeed.SelectionChanged+=(_,_)=>{if(playing){playStart=times[(int)step.Value];watch.Restart();}};
        Unloaded+=(_,_)=>Pause();
    }
    void Export()
    {
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter=carrier?.ArchivePath is not null?"Bambu sliced plate|*.gcode.3mf|G-code|*.gcode":"G-code|*.gcode",FileName=carrier?.ArchivePath is not null?"B3D_Native_"+carrier.Printer+".gcode.3mf":"B3D_Native.gcode",OverwritePrompt=true};
        if(dialog.ShowDialog()!=true)return;
        try{if(dialog.FileName.EndsWith(".3mf",StringComparison.OrdinalIgnoreCase)&&carrier is not null)carrier.ExportPackage(job,dialog.FileName,File.Exists(dialog.FileName));
            else job.Export(dialog.FileName,File.Exists(dialog.FileName));MessageBox.Show("G-code bol uložený. Profil: "+job.Profile.Name);}
        catch(Exception ex){MessageBox.Show(ex.Message,"Export zlyhal");}
    }
    void Start(){if(step.Value>=job.Moves.Count)step.Value=0;playStart=times[(int)step.Value];watch.Restart();playing=true;play.Content="❚❚ Pozastaviť";timer.Start();}
    public void Pause(){playing=false;timer.Stop();watch.Stop();play.Content="▶ Prehrať";}
    void Tick()
    {
        double speed=new[]{1.0,5,20,100}[Math.Clamp(playbackSpeed.SelectedIndex,0,3)];
        double target=playStart+watch.Elapsed.TotalSeconds*speed;
        int at=Array.BinarySearch(times,target);if(at<0)at=~at-1;
        step.Value=Math.Clamp(at,0,job.Moves.Count);if(target>=times[^1]){step.Value=job.Moves.Count;Pause();}
    }
    void SyncLayer()
    {
        int count=(int)step.Value;if(count==0)return;
        updating=true;layer.Value=Math.Clamp(job.Moves[count-1].LayerIndex,0,(int)layer.Maximum);updating=false;
    }
    void ProjectAll()
    {
        if(lastAngle==angle.Value&&lastElevation==elevation.Value&&froms.Length==job.Moves.Count)return;
        lastAngle=angle.Value;lastElevation=elevation.Value;double a=angle.Value*Math.PI/180,b=elevation.Value*Math.PI/180;
        Point Project(B3DPosition p){double x=p.X*Math.Cos(a)-p.Y*Math.Sin(a),y=p.X*Math.Sin(a)+p.Y*Math.Cos(a);return new(x,y*Math.Sin(b)-p.Z*Math.Cos(b));}
        froms=job.Moves.Select(m=>Project(m.From)).ToArray();tos=job.Moves.Select(m=>Project(m.To)).ToArray();
        var scene=job.Moves.Where(m=>m.Kind==B3DMotionKind.Extrude).SelectMany(m=>new[]{Project(m.From),Project(m.To)}).ToArray();
        if(scene.Length==0)scene=new[]{new Point(0,0),new Point(1,1)};
        minX=scene.Min(p=>p.X);maxX=scene.Max(p=>p.X);minY=scene.Min(p=>p.Y);maxY=scene.Max(p=>p.Y);
    }
    void Draw()
    {
        if(canvas.ActualWidth<20||canvas.ActualHeight<20)return;canvas.Children.Clear();ProjectAll();
        int count=(int)step.Value,currentLayer=count==0?-1:job.Moves[count-1].LayerIndex;
        double scale=Math.Min((canvas.ActualWidth-45)/Math.Max(1,maxX-minX),(canvas.ActualHeight-45)/Math.Max(1,maxY-minY))*zoom.Value;
        Point Map(Point p)=>new(canvas.ActualWidth*0.5+pan.X+(p.X-(minX+maxX)*0.5)*scale,
            canvas.ActualHeight*0.5+pan.Y+(p.Y-(minY+maxY)*0.5)*scale);
        Brush[] colors={Brushes.DeepSkyBlue,Brushes.Turquoise,Brushes.Orange,Brushes.LightGreen,Brushes.SlateGray};
        for(int group=0;group<5;group++)
        {
            if(group==4&&showTravel.IsChecked!=true)continue;
            var geometry=new StreamGeometry();using(var context=geometry.Open())
            for(int i=0;i<count;i++)
            {
                var m=job.Moves[i];if(m.Kind is B3DMotionKind.Retract or B3DMotionKind.Unretract)continue;
                if(allLayers.IsChecked!=true&&m.LayerIndex!=currentLayer)continue;
                int key=m.Kind==B3DMotionKind.Travel?4:(int)m.Role;if(key!=group)continue;
                context.BeginFigure(Map(froms[i]),false,false);context.LineTo(Map(tos[i]),true,false);
            }
            geometry.Freeze();canvas.Children.Add(new System.Windows.Shapes.Path{Data=geometry,Stroke=colors[group],StrokeThickness=group==4?0.8:1.3,
                StrokeDashArray=group==4?new DoubleCollection{3,3}:null,IsHitTestVisible=false});
        }
        if(count==0){info.Text="Začiatok • 0 / "+job.Moves.Count+" pohybov";codeContext.Text=string.Join("\n",lines.Take(16));return;}
        var move=job.Moves[count-1];var head=Map(tos[count-1]);var start=Map(froms[count-1]);
        canvas.Children.Add(new Line{X1=start.X,Y1=start.Y,X2=head.X,Y2=head.Y,Stroke=Brushes.OrangeRed,StrokeThickness=2.5,IsHitTestVisible=false});
        var marker=new Ellipse{Width=9,Height=9,Fill=Brushes.OrangeRed};
        Canvas.SetLeft(marker,head.X-4.5);Canvas.SetTop(marker,head.Y-4.5);canvas.Children.Add(marker);
        var phase=move.LayerIndex<0?"čistiaca čiara":move.LayerIndex>(int)layer.Maximum?"ukončenie":"vrstva "+(move.LayerIndex+1);
        info.Text=$"Pohyb {count:N0}/{job.Moves.Count:N0} • {phase} • {move.Kind} • riadok {move.GcodeLine}\n"+
            $"X {move.To.X:0.###}  Y {move.To.Y:0.###}  Z {move.To.Z:0.###} mm • ΔE {move.FilamentDelta:0.######} mm • {move.Speed:0.##} mm/s • čas pohybov {times[count]/60:0.##}/{times[^1]/60:0.##} min";
        int first=Math.Max(0,move.GcodeLine-5);
        codeContext.Text=string.Join("\n",lines.Skip(first).Take(10).Select((text,i)=>(first+i+1==move.GcodeLine?"▶ ":"  ")+(first+i+1)+": "+text));
    }
}

public sealed class B3DNonplanarPreviewWindow : Window
{
    public B3DNonplanarPreviewWindow(B3DPrintJob job,B3DBambuCarrier? carrier=null)
    {
        Title="B3D • VO VÝVOJI • náhľad tlače";Width=1150;Height=850;MinWidth=700;MinHeight=550;
        Content=new B3DPrintPreview(job,carrier);
    }
}

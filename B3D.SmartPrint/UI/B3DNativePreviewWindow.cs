using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using B3D.SmartPrint.Modules.NativeSlicer;

namespace B3D.SmartPrint;

/// <summary>Visualizes calculated paths. This window NEVER exports machine instructions.</summary>
public sealed class B3DNativePreviewWindow : Window
{
    readonly B3DLayerPreview preview;
    readonly Canvas canvas=new() {Background=Brushes.Transparent,ClipToBounds=true};
    readonly Slider layerSlider=new() {Minimum=1,TickFrequency=1,IsSnapToTickEnabled=true,Margin=new Thickness(12,5,12,5)};
    readonly TextBlock layerInfo=new() {Foreground=Brushes.White,FontSize=14,Margin=new Thickness(12,4,12,4)};

    public B3DNativePreviewWindow(B3DLayerPreview value)
    {
        preview=value ?? throw new ArgumentNullException(nameof(value));
        Title="B3D Native • VO VÝVOJI — NEDOKONČENÝ NÁHĽAD";
        Width=950;Height=720;MinWidth=600;MinHeight=450;
        Background=new SolidColorBrush(Color.FromRgb(14,24,38));
        layerSlider.Maximum=Math.Max(1,preview.LayerCount);
        layerSlider.Value=1;
        var root=new DockPanel();Content=root;
        var controls=new StackPanel();DockPanel.SetDock(controls,Dock.Top);root.Children.Add(controls);
        controls.Children.Add(new TextBlock { Text="VO VÝVOJI • NEDOKONČENÝ PROTOTYP • náhľad nepotvrdzuje tlačiteľnosť",
            Foreground=new SolidColorBrush(Color.FromRgb(255,192,108)),Margin=new Thickness(12,10,12,4),FontWeight=FontWeights.Bold});
        controls.Children.Add(layerInfo);controls.Children.Add(layerSlider);
        controls.Children.Add(new TextBlock {Text="Modrá: vonkajšia stena   •   Tyrkysová: vnútorná stena   •   Oranžová: plná výplň   •   Zelená: riedka výplň",
            Foreground=Brushes.LightGray,Margin=new Thickness(12,2,12,8)});
        var warnings=new TextBlock {Text=string.Join(Environment.NewLine,preview.Warnings.Distinct().Take(4)),
            TextWrapping=TextWrapping.Wrap,Foreground=Brushes.LightSalmon,Margin=new Thickness(12,4,12,10),MaxHeight=80};
        DockPanel.SetDock(warnings,Dock.Bottom);root.Children.Add(warnings);
        root.Children.Add(canvas);
        layerSlider.ValueChanged+=(_,_)=>Redraw();canvas.SizeChanged+=(_,_)=>Redraw();
        Loaded+=(_,_)=>Redraw();
    }
    void Redraw()
    {
        if(canvas.ActualWidth<20 || canvas.ActualHeight<20)return;
        canvas.Children.Clear();
        var index=Math.Clamp((int)Math.Round(layerSlider.Value)-1,0,Math.Max(0,preview.LayerCount-1));
        var paths=preview.Paths.Where(x=>x.LayerIndex==index).ToArray();
        layerInfo.Text=$"Vrstva {index+1} / {preview.LayerCount}  •  {paths.Length} dráh  •  "+
            $"{paths.Sum(p=>p.LengthMm):0.##} mm geometrickej dĺžky";
        var points=paths.SelectMany(x=>x.Points).ToArray();
        if(points.Length==0)return;
        var minX=points.Min(p=>p.X);var maxX=points.Max(p=>p.X);
        var minY=points.Min(p=>p.Y);var maxY=points.Max(p=>p.Y);
        var scale=Math.Min((canvas.ActualWidth-38)/Math.Max(1,maxX-minX),
            (canvas.ActualHeight-38)/Math.Max(1,maxY-minY));
        var offsetX=(canvas.ActualWidth-(maxX-minX)*scale)*0.5;
        var offsetY=(canvas.ActualHeight-(maxY-minY)*scale)*0.5;
        foreach(var p in paths)
        {
            var stroke=p.Role switch {
                B3DPathRole.OuterWall=>Brushes.DodgerBlue,
                B3DPathRole.InnerWall=>Brushes.Turquoise,
                B3DPathRole.SolidInfill=>Brushes.Orange,
                _=>Brushes.LightGreen};
            var line=new Polyline {Stroke=stroke,StrokeThickness=p.Role is B3DPathRole.OuterWall ? 2.4 : 1.5,
                SnapsToDevicePixels=true,IsHitTestVisible=false};
            foreach(var pt in p.Points)line.Points.Add(new Point(
                offsetX+(pt.X-minX)*scale,
                canvas.ActualHeight-(offsetY+(pt.Y-minY)*scale)));
            canvas.Children.Add(line);
        }
    }
}

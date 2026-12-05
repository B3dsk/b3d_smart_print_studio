using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using B3D.SmartPrint.Core;
using Path = System.IO.Path;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    string original="",current="",gcodePath="",lastSimulationHash="";
    SimResult? simulation;
    bool internalEdit;

    void OpenGcode(object sender,RoutedEventArgs e)
    {
        var d=new OpenFileDialog{Filter="Text G-code|*.gcode;*.gco;*.gc|All files|*.*"};
        if(d.ShowDialog()!=true)return;
        LoadGcodeFile(d.FileName);
    }

    void LoadGcodeFile(string file)
    {
        try
        {
            var info=new FileInfo(file);
            if(info.Length>100_000_000)throw new InvalidOperationException("G-code je väčší ako limit náhľadu 100 MB.");
            var bytes=File.ReadAllBytes(file);
            if(bytes.Any(b=>b==0))throw new InvalidOperationException("Binárny G-code zatiaľ nie je podporovaný.");
            original=File.ReadAllText(file);
            gcodePath=file;FileLabel.Text=file;
            SetCode(original);
            Status.Text="G-code načítaný. Spusti simuláciu.";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"G-code import",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void SetCode(string code)
    {
        internalEdit=true;current=code;CodeView.Text=code;internalEdit=false;
        lastSimulationHash="";simulation=null;
    }

    void CodeChanged(object sender,TextChangedEventArgs e)
    {
        if(internalEdit)return;
        current=CodeView.Text;lastSimulationHash="";simulation=null;
        Status.Text="G-code bol zmenený • pred exportom znovu simuluj.";
    }

    List<(double,int)> ParseStages()
    {
        var list=new List<(double,int)>();
        foreach(var raw in Stages.Text.Split('\n'))
        {
            var line=raw.Trim();if(line.Length==0)continue;
            var pieces=line.Split(',',';');
            if(pieces.Length!=2 ||
               !double.TryParse(pieces[0].Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out var temp) ||
               !int.TryParse(pieces[1].Trim(),NumberStyles.Integer,CultureInfo.InvariantCulture,out var seconds))
                throw new InvalidOperationException("Etapa musí mať formát napr. 100,120.");
            list.Add((temp,seconds));
        }
        return list;
    }

    void ModifyCode(object sender,RoutedEventArgs e)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(original))throw new InvalidOperationException("Najprv načítaj pôvodný G-code.");
            if(Firmware.SelectedIndex==0)throw new InvalidOperationException("Vyber manuálne overený firmvér.");
            if(!double.TryParse(MaxBed.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var maximum)||maximum<=0)
                throw new InvalidOperationException("Zadaj platný max. limit podložky.");
            SetCode(GCodeEngine.InsertCooling(original,ParseStages(),maximum));
            Status.Text="Úprava pripravená • simulácia je povinná pred exportom.";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"G-code kontrola",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }

    void SimulateCode(object sender,RoutedEventArgs e)
    {
        try
        {
            if(string.IsNullOrWhiteSpace(current))throw new InvalidOperationException("Nie je načítaný G-code.");
            simulation=GCodeEngine.Simulate(current);
            lastSimulationHash=GCodeEngine.Hash(current);
            Summary.Text=$"{simulation.Lines:N0} lines • {simulation.Moves.Count:N0} moves\n"+
                $"Estimated motion+dwell time: {TimeSpan.FromSeconds(simulation.Seconds)}\n"+
                $"{simulation.Events.Count:N0} events";
            Events.ItemsSource=simulation.Events.Select(ev=>$"{TimeSpan.FromSeconds(ev.Seconds)} | {ev.Description} | line {ev.Line}").ToList();
            Warnings.Text=simulation.Warnings.Count==0
                ?"Bez upozornení v podporovanej podmnožine. To nie je certifikácia kompatibility."
                :string.Join(Environment.NewLine,simulation.Warnings);
            DrawGcodePreview();
            Status.Text=simulation.Warnings.Count==0?"Simulácia hotová.":"Simulácia obsahuje upozornenia.";
        }
        catch(Exception ex)
        {
            lastSimulationHash="";simulation=null;
            MessageBox.Show(ex.Message,"G-code simulácia",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
    }

    void CanvasSizeChanged(object sender,SizeChangedEventArgs e)=>DrawGcodePreview();

    void DrawGcodePreview()
    {
        CanvasPreview.Children.Clear();
        if(simulation is null || simulation.Moves.Count<2)return;
        var moves=simulation.Moves;
        double minX=moves.Min(p=>p.X),maxX=moves.Max(p=>p.X),minY=moves.Min(p=>p.Y),maxY=moves.Max(p=>p.Y);
        double width=Math.Max(1,CanvasPreview.ActualWidth-34),height=Math.Max(1,CanvasPreview.ActualHeight-34);
        double scale=Math.Min(width/Math.Max(1,maxX-minX),height/Math.Max(1,maxY-minY));
        int stride=Math.Max(1,moves.Count/15000);
        for(int i=stride;i<moves.Count;i+=stride)
        {
            var a=moves[i-stride];var b=moves[i];
            CanvasPreview.Children.Add(new Line{
                X1=16+(a.X-minX)*scale,Y1=CanvasPreview.ActualHeight-16-(a.Y-minY)*scale,
                X2=16+(b.X-minX)*scale,Y2=CanvasPreview.ActualHeight-16-(b.Y-minY)*scale,
                Stroke=b.Extrude?Brushes.DeepSkyBlue:Brushes.SlateGray,
                StrokeThickness=b.Extrude?1.2:0.5,Opacity=b.Extrude?0.86:0.38
            });
        }
        PreviewLabel.Text=$"{moves.Count:N0} segments • drawing every {stride}";
    }

    void ExportCode(object sender,RoutedEventArgs e)
    {
        try
        {
            if(string.IsNullOrEmpty(gcodePath)||simulation is null||lastSimulationHash!=GCodeEngine.Hash(current))
                throw new InvalidOperationException("Najprv simuluj presne aktuálny obsah.");
            if(simulation.Warnings.Count>0)throw new InvalidOperationException("Simulátor hlási neurčité/nepodporované príkazy. Export je blokovaný.");
            if(Firmware.SelectedIndex==0)throw new InvalidOperationException("Chýba manuálne overený firmvér.");
            var d=new SaveFileDialog{Filter="G-code|*.gcode",FileName=Path.GetFileNameWithoutExtension(gcodePath)+"_B3D.gcode"};
            if(d.ShowDialog()!=true)return;
            if(Path.GetFullPath(d.FileName).Equals(Path.GetFullPath(gcodePath),StringComparison.OrdinalIgnoreCase)||File.Exists(d.FileName))
                throw new InvalidOperationException("B3D neprepíše pôvodný ani existujúci súbor.");
            File.WriteAllText(d.FileName,current,new System.Text.UTF8Encoding(false));
            File.WriteAllText(d.FileName+".sha256.txt",GCodeEngine.Hash(current)+"  "+Path.GetFileName(d.FileName));
            Status.Text="G-code exportovaný. Pred fyzickou tlačou ho over na konkrétnom stroji.";
        }
        catch(Exception ex){MessageBox.Show(ex.Message,"G-code export",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
}

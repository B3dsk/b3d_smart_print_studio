using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    System.Threading.CancellationTokenSource? orcaCancel;
    string? orcaLastGcode;

    void PickOrcaExe(object sender,RoutedEventArgs e)=>PickOrcaFile(OrcaExe,"OrcaSlicer executable|*.exe");
    void PickSliceModel(object sender,RoutedEventArgs e)=>PickOrcaFile(OrcaModel,"Model|*.stl;*.3mf");
    void PickOrcaMachine(object sender,RoutedEventArgs e)=>PickOrcaFile(OrcaMachine,"JSON profile|*.json");
    void PickOrcaProcess(object sender,RoutedEventArgs e)=>PickOrcaFile(OrcaProcess,"JSON profile|*.json");
    void PickOrcaFilament(object sender,RoutedEventArgs e)=>PickOrcaFile(OrcaFilament,"JSON profile|*.json");

    void PickOrcaFile(TextBox target,string filter)
    {
        var d=new OpenFileDialog{Filter=filter};
        if(d.ShowDialog()==true)target.Text=d.FileName;
    }

    void PickOrcaOutput(object sender,RoutedEventArgs e)
    {
        var d=new OpenFolderDialog{Title="OrcaSlicer output"};
        if(d.ShowDialog()==true)OrcaOutput.Text=d.FolderName;
    }

    void StopOrcaSlice(object sender,RoutedEventArgs e)=>orcaCancel?.Cancel();

    async void RunOrcaSlice(object sender,RoutedEventArgs e)
    {
        var request=new OrcaSliceRequest(OrcaExe.Text,OrcaModel.Text,OrcaMachine.Text,
            OrcaProcess.Text,OrcaFilament.Text,OrcaOutput.Text);
        try{OrcaCliBridge.Validate(request);}
        catch(Exception ex){MessageBox.Show(ex.Message,"Orca CLI",MessageBoxButton.OK,MessageBoxImage.Warning);return;}

        orcaLastGcode=null;
        OrcaOpenResult.IsEnabled=false;
        OrcaSliceLog.Clear();
        OrcaSliceButton.IsEnabled=false;
        OrcaStopButton.IsEnabled=true;
        orcaCancel=new System.Threading.CancellationTokenSource();
        OrcaSliceStatus.Text="OrcaSlicer počíta vrstvy...";

        try
        {
            var result=await OrcaCliBridge.RunAsync(request,line=>Dispatcher.BeginInvoke(new Action(()=>{
                OrcaSliceLog.AppendText(line+Environment.NewLine);
                OrcaSliceLog.ScrollToEnd();
            })),orcaCancel.Token);
            orcaLastGcode=result.GcodeFiles.FirstOrDefault();
            OrcaOpenResult.IsEnabled=orcaLastGcode is not null;
            OrcaSliceStatus.Text=$"Exit {result.ExitCode} • G-code {result.GcodeFiles.Count} • gcode.3mf {result.ThreeMfFiles.Count}";
            if(result.ExitCode!=0 || (result.GcodeFiles.Count==0 && result.ThreeMfFiles.Count==0))
                MessageBox.Show("Slicing nedokončený alebo nevznikol nový výstup. Skontroluj log a profily.",
                    "Orca CLI",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        catch(OperationCanceledException){OrcaSliceStatus.Text="Slicing zastavený.";}
        catch(Exception ex){OrcaSliceStatus.Text="Slicing zlyhal: "+ex.Message;}
        finally
        {
            orcaCancel?.Dispose();orcaCancel=null;
            OrcaSliceButton.IsEnabled=true;OrcaStopButton.IsEnabled=false;
        }
    }

    void LoadOrcaGcode(object sender,RoutedEventArgs e)
    {
        if(orcaLastGcode is null||!File.Exists(orcaLastGcode))return;
        LoadGcodeFile(orcaLastGcode);
        GcodeTab.IsSelected=true;
    }
}

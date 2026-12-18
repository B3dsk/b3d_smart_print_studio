using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint;

public partial class MainWindow
{
    StlModel? reductionSource;
    CancellationTokenSource? meshReductionCancellation;
    bool applyingMeshReduction;
    int reductionTarget;
    double reductionProgress;
    string reductionMessage="Najprv načítaj STL.";
    void InitializeMeshReduction()
    {
        foreach(var panel in new[]{ModelReductionPanel,NonplanarReductionPanel})
        {
            panel.TargetChanged=n=>{reductionTarget=n;RefreshMeshReduction();};
            panel.ExportRequested=()=>ExportStl(this,new RoutedEventArgs());
            panel.ApplyRequested=()=>RunMeshReduction();panel.RestoreRequested=RestoreMeshReduction;
            panel.CancelRequested=()=>meshReductionCancellation?.Cancel();
        }
        RefreshMeshReduction();
    }
    void MeshInputChanged()
    {
        if(!applyingMeshReduction)
        {
            meshReductionCancellation?.Cancel();reductionSource=activeModel;reductionTarget=activeModel?.Count??0;
            reductionProgress=0;reductionMessage="Nastav percento odobratia alebo presný cieľ. Redukcia sa spustí tlačidlom.";
        }
        RefreshMeshReduction();
    }
    void RefreshMeshReduction()
    {
        if(ModelReductionPanel is null||NonplanarReductionPanel is null)return;
        foreach(var panel in new[]{ModelReductionPanel,NonplanarReductionPanel})
            panel.SetState(reductionSource?.Count??0,activeModel?.Count??0,reductionTarget,meshReductionCancellation is not null,
                reductionSource is not null&&!ReferenceEquals(activeModel,reductionSource),reductionProgress,reductionMessage);
    }
    void RestoreMeshReduction()
    {
        if(reductionSource is null||meshReductionCancellation is not null)return;
        activeModel=reductionSource;transformBase=activeModel;ResetFields();reductionTarget=reductionSource.Count;reductionProgress=0;reductionMessage="Model pred redukciou bol obnovený.";
        applyingMeshReduction=true;try{UpdateModel();}finally{applyingMeshReduction=false;}
    }
    async void RunMeshReduction()
    {
        if(reductionSource is null||meshReductionCancellation is not null||npCancellation is not null||nativePreviewCancellation is not null)return;
        var source=reductionSource;int target=reductionTarget;
        using var cancellation=new CancellationTokenSource();meshReductionCancellation=cancellation;
        reductionProgress=0;reductionMessage="Pripravujem redukciu celej siete…";RefreshMeshReduction();
        NonplanarRunButton.IsEnabled=false;NativePreviewButton.IsEnabled=false;
        try
        {
            var progress=new Progress<B3DReductionProgress>(p=>
            {
                if(nativeWindowClosed||cancellation.IsCancellationRequested||meshReductionCancellation!=cancellation)return;
                reductionProgress=p.Percent;reductionMessage=$"{p.Stage} • {p.Triangles:N0} trojuholníkov • {p.Percent:0} %";RefreshMeshReduction();
            });
            var result=await Task.Run(()=>B3DMeshReducer.Reduce(source,target,cancellation.Token,progress),cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if(nativeWindowClosed||!ReferenceEquals(reductionSource,source))return;
            activeModel=result.Model;transformBase=activeModel;ResetFields();reductionProgress=100;
            reductionMessage=$"Hotovo: {result.OriginalCount:N0} → {result.Model.Count:N0}. Odobraté {result.OriginalCount-result.Model.Count:N0} ({100.0*(result.OriginalCount-result.Model.Count)/result.OriginalCount:0.###} %)."+
                (result.TargetReached?"":" Ochrana povrchu zastavila redukciu pred zadaným cieľom.")+ $" Zmena plochy {result.AreaChangePercent:+0.###;-0.###;0} %"+
                (result.VolumeChangePercent.HasValue?$", objemu {result.VolumeChangePercent.Value:+0.###;-0.###;0} %.":". Objem nebol vyhodnotený.");
            applyingMeshReduction=true;try{UpdateModel();}finally{applyingMeshReduction=false;}
            Status.Text=$"Redukcia: {source.Count:N0} → {result.Model.Count:N0} trojuholníkov.";
        }
        catch(OperationCanceledException){if(ReferenceEquals(reductionSource,source))reductionMessage="Redukcia zrušená. Aktívny model sa nezmenil.";}
        catch(Exception ex){reductionMessage="Redukcia odmietnutá: "+ex.Message;if(!nativeWindowClosed)MessageBox.Show(ex.Message,"Redukcia siete");}
        finally
        {
            if(meshReductionCancellation==cancellation)meshReductionCancellation=null;
            if(!nativeWindowClosed){RefreshMeshReduction();NonplanarRunButton.IsEnabled=npCancellation is null;NativePreviewButton.IsEnabled=nativePreviewCancellation is null;}
        }
    }
}

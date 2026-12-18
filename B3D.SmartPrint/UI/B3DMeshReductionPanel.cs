using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Core;

namespace B3D.SmartPrint;

public sealed class B3DMeshReductionPanel : GroupBox
{
    readonly Slider amount=new(){Minimum=0,Maximum=99.999,SmallChange=.1,LargeChange=5,TickFrequency=10,IsMoveToPointEnabled=true,Margin=new Thickness(5)};
    readonly TextBox target=new();
    readonly TextBlock counts=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBlock selection=new(){TextWrapping=TextWrapping.Wrap};
    readonly TextBlock status=new(){TextWrapping=TextWrapping.Wrap};
    readonly ProgressBar progress=new(){Height=8,Minimum=0,Maximum=100,Margin=new Thickness(4)};
    readonly Button export=new(){Content="Uložiť aktívny STL…"};
    readonly Button apply=new(){Content="Zredukovať a zobraziť"},restore=new(){Content="Obnoviť pred redukciou"},preset=new(){Content="Do 100 000"},cancel=new(){Content="Zrušiť"};
    bool updating;int original;
    public Action<int>? TargetChanged;
    public Action? ApplyRequested,RestoreRequested,CancelRequested,ExportRequested;
    public B3DMeshReductionPanel()
    {
        SetResourceReference(ForegroundProperty,"TextFg");SetResourceReference(BorderBrushProperty,"OutlineBrush");Margin=new Thickness(4);Padding=new Thickness(8);
        Header="Redukcia trojuholníkov";var panel=new StackPanel();Content=panel;
        panel.Children.Add(counts);panel.Children.Add(new TextBlock{Text="Odobrať z pôvodnej siete (%)",TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(amount);panel.Children.Add(selection);
        panel.Children.Add(new TextBlock{Text="Cieľový počet trojuholníkov"});panel.Children.Add(target);
        var row=new WrapPanel();row.Children.Add(preset);row.Children.Add(apply);panel.Children.Add(row);
        panel.Children.Add(restore);panel.Children.Add(export);panel.Children.Add(cancel);panel.Children.Add(progress);panel.Children.Add(status);
        panel.Children.Add(new TextBlock{Text="Mierka rozmerov nemení počet trojuholníkov. Redukcia môže zmeniť detaily a rozmery; pred tlačou skontroluj výsledok.",TextWrapping=TextWrapping.Wrap});
        amount.ValueChanged+=(_,_)=>{if(!updating&&original>0)TargetChanged?.Invoke(B3DMeshReducer.Target(original,100-amount.Value));};
        target.TextChanged+=(_,_)=>
        {
            if(updating||original==0)return;
            var text=target.Text.Replace(" ","").Replace("\u00a0","").Replace("\u202f","");
            if(int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int n)&&n>=Math.Min(4,original)&&n<=original)TargetChanged?.Invoke(n);
            else {apply.IsEnabled=false;selection.Text="Zadaj celé číslo od "+Math.Min(4,original).ToString("N0")+" do "+original.ToString("N0")+".";}
        };
        export.Click+=(_,_)=>ExportRequested?.Invoke();
        apply.Click+=(_,_)=>ApplyRequested?.Invoke();restore.Click+=(_,_)=>RestoreRequested?.Invoke();cancel.Click+=(_,_)=>CancelRequested?.Invoke();
        preset.Click+=(_,_)=>TargetChanged?.Invoke(Math.Min(100000,original));
        SetState(0,0,0,false,false,0,"Najprv načítaj STL.");
    }
    public void SetState(int baseline,int current,int desired,bool busy,bool canRestore,double percent,string message)
    {
        updating=true;
        try
        {
            original=baseline;counts.Text=baseline==0?"Žiadny model":$"Pred redukciou: {baseline:N0}\nAktuálne v modeli: {current:N0}\nSkutočne odobraté: {baseline-current:N0} ({100.0*(baseline-current)/baseline:0.###} %)";
            double removed=baseline==0?0:100.0*(baseline-desired)/baseline;
            amount.Value=Math.Clamp(removed,0,99.999);
            selection.Text=baseline==0?"Cieľ: —":$"Cieľ: {desired:N0} • odobrať {baseline-desired:N0} ({removed:0.###} %)";
            string value=baseline==0?"":desired.ToString(CultureInfo.InvariantCulture);
            if(target.Text!=value){target.Text=value;target.CaretIndex=target.Text.Length;}
            amount.IsEnabled=baseline>0&&!busy;target.IsReadOnly=busy||baseline==0;
            export.IsEnabled=current>0&&!busy;apply.IsEnabled=baseline>0&&!busy;restore.IsEnabled=canRestore&&!busy;preset.IsEnabled=baseline>100000&&!busy;cancel.IsEnabled=busy;
            progress.Value=Math.Clamp(percent,0,100);status.Text=message;
        }
        finally{updating=false;}
    }
}

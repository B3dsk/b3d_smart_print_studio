using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using B3D.SmartPrint.Core.Localization;

namespace B3D.SmartPrint;

public partial class MainWindow : Window
{
    readonly LanguageCatalog language = new();

    public MainWindow()
    {
        InitializeComponent();
        language.Load("sk");
        InitializeProfileTab();
        InitializeModelWorkspace();
        Status.Text=language.Get("status.ready");
    }

    void ChangeLanguage(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized || LanguageSelect is null)return;
        var codes=new[]{"sk","en","cz","de","pl","fr","es","it","hu"};
        var selected=codes[Math.Clamp(LanguageSelect.SelectedIndex,0,codes.Length-1)];
        if(!language.Load(selected)){Status.Text="Language file unavailable.";return;}
        AppTitle.Text=language.Get("app.title");
        AppSubtitle.Text=language.Get("app.subtitle");
        AlphaWarning.Text=language.Get("app.development");
        DevelopmentBanner.Text=language.Get("app.warning");
        Title=language.Get("app.title")+" • "+language.Get("app.development");
        GcodeTab.Header=language.Get("tab.gcode");
        ModelTab.Header=language.Get("tab.model");
        PilotTab.Header=language.Get("tab.pilot");
        OpenGcodeButton.Content=language.Get("button.open.gcode");
        OpenStlButton.Content=language.Get("button.open.stl");
        SimulateButton.Content=language.Get("button.simulate");
        ExportButton.Content=language.Get("button.export");
        Status.Text=language.Get("status.lang");
    }

    void ChangeTheme(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized || ThemeSelect is null)return;
        var index=Math.Max(0,ThemeSelect.SelectedIndex);
        var palette=index switch
        {
            1 => ("#F4F7FB","#FFFFFF","#FFFFFF","#142033","#365777","#1569C7"),
            2 => ("#11151C","#1B2330","#222D3B","#F3F6FA","#4A6079","#3C8DDB"),
            3 => ("#050812","#0D1425","#111D33","#EDF6FF","#283E61","#675CFF"),
            4 => ("#202124","#2B2D31","#32353A","#F1F1F1","#555A62","#68717C"),
            _ => ("#0B1422","#132439","#18293B","#EEF4FD","#354E6A","#2079D6")
        };
        Resources["WindowBg"]=Brush(palette.Item1);
        Resources["PanelBg"]=Brush(palette.Item2);
        Resources["InputBg"]=Brush(palette.Item3);
        Resources["TextFg"]=Brush(palette.Item4);
        Resources["OutlineBrush"]=Brush(palette.Item5);
        Resources["AccentBrush"]=Brush(palette.Item6);
        Resources["MutedFg"]=index==1?Brush("#52677C"):Brush("#AFC2D6");
    }

    static SolidColorBrush Brush(string hex)
    {
        var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}

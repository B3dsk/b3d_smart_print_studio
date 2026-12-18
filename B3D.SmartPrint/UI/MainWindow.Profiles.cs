using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using B3D.SmartPrint.Modules.Profiles;
using Microsoft.Win32;

namespace B3D.SmartPrint;

public sealed class ProfileFieldRow
{
    public required string Key {get;init;}
    public required string Original {get;init;}
    public string Value {get;set;} = "";
}

public partial class MainWindow
{
    readonly B3DProfileCatalog profileCatalog=new();
    readonly ObservableCollection<ProfileFieldRow> profileRows=new();
    B3DProfile? shownProfile;

    void SelectProfiles(object sender, RoutedEventArgs e) => ProfilesTab.IsSelected = true;

    async void LoadIncludedProfiles(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadIncludedProfiles;
        var root = Path.Combine(AppContext.BaseDirectory, "OrcaProfiles");
        if (!Directory.Exists(root)) return;
        ProfileImportStatus.Text = "Načítavam profily výrobcov pre OrcaSlicer 2.5.4…";
        try
        {
            var included = await Task.Run(() => {
                var catalog = new B3DProfileCatalog();
                catalog.ImportOrcaDirectory(root);
                return catalog;
            });
            if (nativeWindowClosed) return;
            foreach (var preset in included.Entries) profileCatalog.Add(preset);
            profileCatalog.Issues.AddRange(included.Issues);
            RefreshMachineProfiles();
            UpdateProfileCounters();
        }
        catch (Exception ex) { ProfileImportStatus.Text = ex.Message; }
    }

    void InitializeProfileTab()
    {
        Loaded += LoadIncludedProfiles;
        ProfileFieldsGrid.ItemsSource=profileRows;
        RefreshMachineProfiles();
    }

    void DiscoverLocalProfiles(object sender,RoutedEventArgs e)
    {
        var sources=B3DProfileSourceLocator.DetectLocalSources();
        foreach(var source in sources)
        {
            try {profileCatalog.ImportOrcaDirectory(source.Folder);}
            catch(Exception ex){profileCatalog.Issues.Add(new B3DProfileIssue(ex.Message,source.Folder));}
        }
        RefreshMachineProfiles();UpdateProfileCounters();
        if(sources.Count==0)MessageBox.Show("Nenašiel som žiadne lokálne Orca/Bambu profily. Vyber ich priečinok ručne.","B3D Profile Manager");
    }
    void ImportOrcaProfiles(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog {Title="Vyber priečinok resources\\profiles z OrcaSlicer alebo Bambu Studio"};
        if(dialog.ShowDialog()!=true)return;
        try {profileCatalog.ImportOrcaDirectory(dialog.FolderName);RefreshMachineProfiles();UpdateProfileCounters();}
        catch(Exception ex){MessageBox.Show(ex.Message,"Import profilov",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void ImportPrusaProfiles(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog {Filter="PrusaSlicer vendor INI|*.ini"};
        if(dialog.ShowDialog()!=true)return;
        try {B3DPrusaIniImporter.Import(dialog.FileName,profileCatalog);RefreshMachineProfiles();UpdateProfileCounters();}
        catch(Exception ex){MessageBox.Show(ex.Message,"Import profilov",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void UpdateProfileCounters()
    {
        ProfileImportStatus.Text=$"Načítané: {profileCatalog.Count(ProfileKind.MachineModel)} modelov, "+
            $"{profileCatalog.Count(ProfileKind.Machine)} konfigurácií trysiek/strojov, "+
            $"{profileCatalog.Count(ProfileKind.Filament)} filamentov a {profileCatalog.Count(ProfileKind.Process)} procesov. "+
            $"Problémy importu: {profileCatalog.Issues.Count}.";
        ProfileWarnings.Text=string.Join(Environment.NewLine,profileCatalog.Issues.Take(25)
            .Select(x=>x.Message+" | "+x.SourcePath));
    }
    void OnProfileSearchChanged(object sender,TextChangedEventArgs e)
    {
        if(!IsInitialized)return;
        RefreshMachineProfiles();
    }
    void RefreshMachineProfiles()
    {
        var term=ProfileSearch.Text.Trim();
        var previous=(ProfileMachines.SelectedItem as B3DProfile)?.SourcePath;
        var machines=profileCatalog.Selectable(ProfileKind.Machine)
            .Where(p=>term.Length==0 || p.Name.Contains(term,StringComparison.OrdinalIgnoreCase)
                || p.Vendor.Contains(term,StringComparison.OrdinalIgnoreCase))
            .ToArray();
        ProfileMachines.ItemsSource=machines;
        ProfileMachines.SelectedItem=machines.FirstOrDefault(p=>p.SourcePath==previous)??machines.FirstOrDefault();
        UpdateProfileMatches();
    }
    void OnProfileMachineChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized)return;
        UpdateProfileMatches();
    }
    void UpdateProfileMatches()
    {
        var machine=ProfileMachines.SelectedItem as B3DProfile;
        if(machine is null)
        {
            ProfileFilaments.ItemsSource=null;ProfileProcesses.ItemsSource=null;
            ProfileDetails.Text="Vyber model tlačiarne.";return;
        }
        var previousFilament=(ProfileFilaments.SelectedItem as B3DProfile)?.Name;
        var previousProcess=(ProfileProcesses.SelectedItem as B3DProfile)?.Name;
        B3DProfile[] Options(ProfileKind kind)=>profileCatalog.Selectable(kind)
            .Where(p=>B3DProfileCatalog.IsCompatible(profileCatalog.Resolve(p),machine.Name)!=false)
            .ToArray();
        var defaults=profileCatalog.Resolve(machine);
        var defaultFilament=defaults.GetList("default_filament_profile").FirstOrDefault();
        var defaultProcess=defaults.Get("default_print_profile");
        var filaments=Options(ProfileKind.Filament);
        var processes=Options(ProfileKind.Process);
        ProfileFilaments.ItemsSource=filaments;ProfileProcesses.ItemsSource=processes;
        ProfileFilaments.SelectedItem=filaments.FirstOrDefault(p=>p.Name==defaultFilament && p.Vendor==machine.Vendor)??filaments.FirstOrDefault(p=>p.Name==defaultFilament)??filaments.FirstOrDefault(p=>p.Name==previousFilament);
        ProfileProcesses.SelectedItem=processes.FirstOrDefault(p=>p.Name==defaultProcess && p.Vendor==machine.Vendor)??processes.FirstOrDefault(p=>p.Name==defaultProcess)??processes.FirstOrDefault(p=>p.Name==previousProcess);
        ShowSelectedProfileDetails();
    }
    void OnProfilePresetChanged(object sender,SelectionChangedEventArgs e)
    {
        if(IsInitialized)ShowSelectedProfileDetails();
    }
    void OnProfileDetailSourceChanged(object sender,SelectionChangedEventArgs e)
    {
        if(IsInitialized)ShowSelectedProfileDetails();
    }
    void ShowSelectedProfileDetails()
    {
        var machine=ProfileMachines.SelectedItem as B3DProfile;
        shownProfile=ProfileDetailSource.SelectedIndex switch {
            1 => ProfileFilaments.SelectedItem as B3DProfile,
            2 => ProfileProcesses.SelectedItem as B3DProfile,
            _ => machine
        };
        profileRows.Clear();
        if(shownProfile is null)return;
        var resolved=profileCatalog.Resolve(shownProfile);
        foreach(var pair in resolved.Fields.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase))
        {
            var value=B3DProfile.Scalar(pair.Value);
            profileRows.Add(new ProfileFieldRow {Key=pair.Key,Original=value,Value=value});
        }
        ProfileDetails.Text=$"{shownProfile.Name}\nZdroj: {shownProfile.SourceProject} | {shownProfile.Vendor}\n"+
            $"Súbor: {shownProfile.SourcePath}\nDedenie: {(shownProfile.Parent.Length==0?"žiadne":shownProfile.Parent)}\n"+
            "Úpravy sa ukladajú zvlášť od zdroja. Neznamenajú certifikáciu pre výrobu.";
        ProfileWarnings.Text=string.Join(Environment.NewLine,resolved.Issues.Select(i=>i.Message));
    }
    void SaveSelectedProfileOverrides(object sender,RoutedEventArgs e)
    {
        if(shownProfile is null)return;
        try {
            ProfileFieldsGrid.CommitEdit();ProfileFieldsGrid.CommitEdit();
            var changes=profileRows.Where(p=>p.Value!=p.Original)
                .ToDictionary(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase);
            // Immutable metadata and identity keys are not legal user overrides.
            foreach(var key in new[]{"name","type","inherits","setting_id","filament_id","from"})
                if(changes.ContainsKey(key)) throw new InvalidOperationException("Identifikátor zdrojového profilu nemožno prepísať: "+key);
            var path=B3DProfileOverrides.Save(shownProfile,changes);
            Status.Text=$"B3D úpravy uložené: {changes.Count} položiek. "+path;
            MessageBox.Show($"Uložené {changes.Count} upravených parametrov.\n{path}\n\nZdrojový profil nebol zmenený. Zmeny zatiaľ NIE sú automaticky používané Orca CLI.","B3D profil");
        }catch(Exception ex){MessageBox.Show(ex.Message,"B3D Profile Manager",MessageBoxButton.OK,MessageBoxImage.Warning);}
    }
    void SendProfilesToNativePreview(object sender,RoutedEventArgs e)
    {
        if(ProfileMachines.SelectedItem is not B3DProfile machine ||
           ProfileProcesses.SelectedItem is not B3DProfile process)return;
        var mr=profileCatalog.Resolve(machine);
        var pr=profileCatalog.Resolve(process);
        var warnings=new List<string>();
        if(mr.Issues.Count>0 || pr.Issues.Count>0)
        {MessageBox.Show("Najprv oprav chýbajúce zdedené profily.", "B3D Native");return;}
        static void Put(System.Windows.Controls.TextBox target,double? v,double minimum,double maximum)
        {
            if(v.HasValue && v>=minimum && v<=maximum)target.Text=v.Value.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture);
        }
        Put(NativeLayerHeight,B3DProfileValidator.FirstNumber(pr,"layer_height"),0.02,1.2);
        var width=B3DProfileValidator.FirstNumber(pr,"line_width","outer_wall_line_width");
        if(width.HasValue && width>0) Put(NativeLineWidth,width,0.1,3);
        else warnings.Add("Šírka čiary nie je absolútnou hodnotou; ponechal som pôvodné nastavenie.");
        Put(NativeWallCount,B3DProfileValidator.FirstNumber(pr,"wall_loops","perimeters"),1,20);
        Put(NativeBottomLayers,B3DProfileValidator.FirstNumber(pr,"bottom_shell_layers","bottom_solid_layers"),0,100);
        Put(NativeTopLayers,B3DProfileValidator.FirstNumber(pr,"top_shell_layers","top_solid_layers"),0,100);
        var pattern=pr.Get("sparse_infill_pattern");
        var density=pr.Get("sparse_infill_density").TrimEnd('%');
        if ((string.IsNullOrWhiteSpace(pattern)||pattern.Equals("rectilinear",StringComparison.OrdinalIgnoreCase)||pattern.Equals("line",StringComparison.OrdinalIgnoreCase)) &&
            double.TryParse(density,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var percent) && percent>0 && percent<=100 &&
            double.TryParse(NativeLineWidth.Text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var lineWidth))
        {
            Put(NativeSparseSpacing,lineWidth*100/percent,0.1,100);
            warnings.Add("Rozstup výplne je aproximácia pre náš experimentálny lineárny raster, nie ekvivalent OrcaSlicera.");
        }
        else warnings.Add("Vzor/hustotu výplne nemožno presne prevziať; zostalo pôvodné nastavenie.");
        ProfileWarnings.Text=string.Join(Environment.NewLine,warnings)+"\nB3D Native Preview nie je výrobný slicer.";
        Status.Text="Parametre vývojového náhľadu načítané z procesu; zobraz Model Studio.";
    }
    void ValidateSelectedProfiles(object sender,RoutedEventArgs e)
    {
        var m=ProfileMachines.SelectedItem as B3DProfile;var f=ProfileFilaments.SelectedItem as B3DProfile;
        var p=ProfileProcesses.SelectedItem as B3DProfile;
        if(m is null||f is null||p is null){MessageBox.Show("Vyber stroj, filament a proces.");return;}
        var check=B3DProfileValidator.Evaluate(profileCatalog.Resolve(m),profileCatalog.Resolve(f),profileCatalog.Resolve(p));
        ProfileWarnings.Text=string.Join(Environment.NewLine,check.Findings.Select(x=>$"[{x.Severity}] {x.Code}: {x.Message}"));
        Status.Text=check.HasErrors?"Profilová kombinácia obsahuje chyby.":"Základné kontroly dokončené; výrobné overenie stále potrebné.";
    }
    void UseSelectedProfilesForOrca(object sender,RoutedEventArgs e)
    {
        var m=ProfileMachines.SelectedItem as B3DProfile;var f=ProfileFilaments.SelectedItem as B3DProfile;
        var p=ProfileProcesses.SelectedItem as B3DProfile;
        if(m is null||f is null||p is null){MessageBox.Show("Vyber tri profily.");return;}
        if(new[]{m,f,p}.Any(x=>!x.SourcePath.EndsWith(".json",StringComparison.OrdinalIgnoreCase)))
        {MessageBox.Show("Do Orca CLI možno priradiť iba pôvodné Orca JSON profily. Prusa INI nemožno bezpečne použiť bez konverzie.");return;}
        var check=B3DProfileValidator.Evaluate(profileCatalog.Resolve(m),profileCatalog.Resolve(f),profileCatalog.Resolve(p));
        if(check.HasErrors){ValidateSelectedProfiles(sender,e);MessageBox.Show("Nekompatibilné profily. Priradenie zastavené.");return;}
        OrcaMachine.Text=m.SourcePath;OrcaFilament.Text=f.SourcePath;OrcaProcess.Text=p.SourcePath;
        OrcaTab.IsSelected=true;
        Status.Text="Zdrojové Orca profily priradené. Skontroluj dedenie, nastavenia a model pred slicingom.";
    }
}

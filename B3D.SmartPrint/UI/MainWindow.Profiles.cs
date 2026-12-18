using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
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
    B3DProfileCatalog profileCatalog=new();
    int catalogRevision;
    bool refreshingProfiles;
    readonly ObservableCollection<ProfileFieldRow> profileRows=new();
    B3DProfile? shownProfile;

    void SelectProfiles(object sender, RoutedEventArgs e) => ProfilesTab.IsSelected = true;

    void InitializeProfileTab()
    {
        ProfileFieldsGrid.ItemsSource=profileRows;
        OrcaExe.Text=B3DProfileSourceLocator.FindOrcaExecutable()??"";
        if(OrcaExe.Text.Length==0)
            OrcaSliceStatus.Text="Vyber orca-slicer.exe. Na rezanie v karte Pracovná plocha ho nepotrebuješ.";
        OrcaExe.TextChanged+=(_,_)=>{
            OrcaSliceStatus.Text="Vyber tlačové profily a priečinok pre výsledok.";
            LoadInstalledProfiles();
        };
        Loaded+=(_,_)=>LoadInstalledProfiles();
        RefreshMachineProfiles();
    }

    void LoadInstalledProfiles()
    {
        var source=B3DProfileSourceLocator.DetectLocalSources(OrcaExe.Text,includeUserPresets:false).FirstOrDefault();
        if(source is not null) ImportProfiles(new[]{source.Folder});
        else ProfileImportStatus.Text="Vyber priečinok s profilmi alebo vyhľadaj lokálne používateľské profily.";
    }

    async void ImportProfiles(string[] folders,string? ini=null)
    {
        int revision=++catalogRevision;
        ProfileImportStatus.Text="Načítavam lokálne profily…";
        var existing=profileCatalog.Entries.ToArray();
        try
        {
            var imported=await Task.Run(() => {
                var catalog = new B3DProfileCatalog();
                foreach(var preset in existing)catalog.Add(preset);
                if(ini!=null)B3DPrusaIniImporter.Import(ini,catalog);
                foreach(var root in folders)
                {
                    try{catalog.ImportOrcaDirectory(root);}
                    catch(Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {catalog.Issues.Add(new(ex.Message,root));}
                }
                foreach(var p in catalog.Entries.Where(p=>p.Selectable && p.Kind is ProfileKind.Filament or ProfileKind.Process))
                    catalog.CanSelect(p,"");
                return catalog;
            });
            if(nativeWindowClosed || revision!=catalogRevision)return;
            profileCatalog=imported;
            RefreshMachineProfiles();
            UpdateProfileCounters();
        }
        catch(Exception ex){if(revision==catalogRevision)ProfileImportStatus.Text=ex.Message;}
    }

    void DiscoverLocalProfiles(object sender,RoutedEventArgs e)
    {
        var sources=B3DProfileSourceLocator.DetectLocalSources(OrcaExe.Text);
        if(sources.Count==0)MessageBox.Show("Nenašiel som žiadne lokálne Orca/Bambu profily. Vyber ich priečinok ručne.","B3D Profile Manager");
        else ImportProfiles(sources.Select(s=>s.Folder).ToArray());
    }
    void ImportOrcaProfiles(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog {Title="Vyber priečinok resources\\profiles z OrcaSlicer alebo Bambu Studio"};
        if(dialog.ShowDialog()!=true)return;
        ImportProfiles(new[]{dialog.FolderName});
    }
    void ImportPrusaProfiles(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog {Filter="PrusaSlicer vendor INI|*.ini"};
        if(dialog.ShowDialog()!=true)return;
        ImportProfiles(Array.Empty<string>(),dialog.FileName);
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
        refreshingProfiles=true;
        ProfileMachines.ItemsSource=machines;
        ProfileMachines.SelectedItem=machines.FirstOrDefault(p=>p.SourcePath==previous)??machines.FirstOrDefault();
        refreshingProfiles=false;
        UpdateProfileMatches();
    }
    void OnProfileMachineChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!IsInitialized || refreshingProfiles)return;
        UpdateProfileMatches();
    }
    void UpdateProfileMatches()
    {
        var machine=ProfileMachines.SelectedItem as B3DProfile;
        if(machine is null)
        {
            ProfileFilaments.ItemsSource=null;ProfileProcesses.ItemsSource=null;
            profileRows.Clear();shownProfile=null;
            ProfileDetails.Text="Vyber model tlačiarne.";return;
        }
        var previousFilament=(ProfileFilaments.SelectedItem as B3DProfile)?.Name;
        var previousProcess=(ProfileProcesses.SelectedItem as B3DProfile)?.Name;
        B3DProfile[] Options(ProfileKind kind)=>profileCatalog.Selectable(kind)
            .Where(p=>profileCatalog.CanSelect(p,machine.Name))
            .OrderByDescending(p=>p.CatalogRoot==machine.CatalogRoot)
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
        if(shownProfile is null)
        {
            ProfileDetails.Text="Vyber profil v ľavom paneli.";
            ProfileWarnings.Clear();
            return;
        }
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
           ProfileProcesses.SelectedItem is not B3DProfile process)
        {MessageBox.Show("Vyber tlačiareň a tlačový proces.");return;}
        var mr=profileCatalog.Resolve(machine);
        var pr=profileCatalog.Resolve(process);
        var warnings=new List<string>();
        if(mr.Issues.Count>0 || pr.Issues.Count>0)
        {MessageBox.Show("Najprv oprav chýbajúce zdedené profily.", "B3D Native");return;}
        var height=B3DProfileValidator.FirstNumber(pr,"layer_height");
        var width=B3DProfileValidator.FirstNumber(pr,"line_width","outer_wall_line_width","extrusion_width");
        if(height is not (>=0.02 and <=0.3) || width is not (>=0.375 and <=2.5))
        {
            MessageBox.Show("B3D potrebuje výšku vrstvy 0,02–0,30 mm a absolútnu šírku stopy 0,375–2,5 mm. Pre tento profil použi externý slicer alebo nastav hodnoty na pracovnej ploche ručne.","Nastavenia procesu");
            return;
        }
        void CopyCount(TextBox workspace,string label,int min,int max,params string[] keys)
        {
            var value=B3DProfileValidator.FirstNumber(pr,keys);
            if(value.HasValue && value>=min && value<=max && value==Math.Truncate(value.Value))
                workspace.Text=value.Value.ToString(CultureInfo.InvariantCulture);
            else warnings.Add("Pôvodné nastavenie zostalo zachované pre "+label+".");
        }
        PrintConfirmed.IsChecked=false;
        BambuSameModel.IsChecked=false;
        NpLayer.Text=height.Value.ToString(CultureInfo.InvariantCulture);
        NpWidth.Text=width.Value.ToString(CultureInfo.InvariantCulture);
        CopyCount(NpWalls,"steny",1,20,"wall_loops","perimeters");
        CopyCount(NpBottom,"spodné vrstvy",0,100,"bottom_shell_layers","bottom_solid_layers");
        CopyCount(NpTop,"vrchné vrstvy",0,100,"top_shell_layers","top_solid_layers");
        var density=pr.Get("sparse_infill_density");
        if(string.IsNullOrWhiteSpace(density))density=pr.Get("fill_density");
        if(double.TryParse(density.TrimEnd('%'),NumberStyles.Float,CultureInfo.InvariantCulture,out var percent) &&
            percent is >=1 and <=100 && width.Value*100/percent<=100)
        {
            NpDensity.Text=percent.ToString(CultureInfo.InvariantCulture);
            NpSolidPrint.IsChecked=percent==100;
        }
        else warnings.Add("Hustotu výplne sa nepodarilo prevziať. Skontroluj pôvodnú hodnotu.");
        var notice="B3D používa vlastnú lineárnu výplň. Stroj, materiál, teploty a rýchlosti nastav samostatne.";
        ProfileWarnings.Text=string.Join(Environment.NewLine,warnings.Append(notice));
        ModelTab.IsSelected=true;
        Status.Text="Proces "+process.Name+" • "+notice;
        if(warnings.Count>0)MessageBox.Show(ProfileWarnings.Text,"Čiastočný prenos procesu");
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

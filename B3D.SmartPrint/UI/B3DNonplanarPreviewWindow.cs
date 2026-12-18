using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using B3D.SmartPrint.Modules.NativeSlicer;
using B3D.SmartPrint.Modules.Printing;

namespace B3D.SmartPrint;

public sealed class B3DPrintPreview : UserControl
{
    readonly B3DPrintJob job;
    readonly B3DBambuCarrier? carrier;
    readonly Slider step = new() { Minimum = 0, IsSnapToTickEnabled = true, ToolTip = "Pohyb" };
    readonly Slider layer = new() { Minimum = 1, Orientation = Orientation.Vertical, IsSnapToTickEnabled = true,
        Width = 32, ToolTip = "Vrstva • šípkami po jednej vrstve" };
    readonly ComboBox speed = new() { Width = 68, VerticalAlignment = VerticalAlignment.Center };
    readonly Button play = ActionButton("▶ Prehrať");
    readonly TextBlock position = new() { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold };
    readonly TextBlock progress = new() { Foreground = Brushes.LightGray };
    readonly TextBox code = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), FontSize = 12,
        Background = new SolidColorBrush(Color.FromRgb(18,30,45)), Foreground = Brushes.LightGray,
        Height = 84, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly Stopwatch watch = new();
    readonly double[] times;
    static readonly double[] PlaybackRates = { 1,5,20,100 };
    readonly int[] ends;
    readonly PathView view;
    int[]? lineStarts;
    bool syncing;
    double playStart;

    internal readonly CheckBox SlopeSwitch = new();
    internal int LayerCount => ends.Length;
    internal int CurrentLayer
    {
        get => (int)layer.Value;
        set => layer.Value = Math.Clamp(value, 1, Math.Max(1, LayerCount));
    }
    internal int CurrentMove => (int)step.Value;
    internal int VisibleSegments => view.VisibleSegments;

    static Button ActionButton(string label) => new() { Content = label, Margin = new Thickness(3),
        Padding = new Thickness(9,6,9,6), VerticalAlignment = VerticalAlignment.Center };

    public B3DPrintPreview(B3DPrintJob value, B3DBambuCarrier? bambuCarrier = null)
    {
        job = value;
        carrier = bambuCarrier;
        Background = new SolidColorBrush(Color.FromRgb(13,22,35));
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        times = new double[job.Moves.Count+1];
        var lastExtrusion = new List<int>();
        double filament = 0;
        for (int i = 0; i < job.Moves.Count; i++)
        {
            var move = job.Moves[i];
            times[i+1] = times[i]+move.DurationSeconds;
            if (!double.IsFinite(times[i+1]) || move.DurationSeconds < 0 ||
                Math.Max(Math.Abs(move.To.X),Math.Max(Math.Abs(move.To.Y),Math.Abs(move.To.Z))) > 1_000_000)
                throw new InvalidDataException("Neplatná poloha alebo čas pohybu v náhľade.");
            if (move.Kind != B3DMotionKind.Extrude) continue;
            filament += move.FilamentDelta;
            if (move.LayerIndex < 0) continue;
            if (move.LayerIndex >= 20000) throw new InvalidDataException("Číslo vrstvy presahuje limit prehrávača.");
            while (lastExtrusion.Count <= move.LayerIndex) lastExtrusion.Add(0);
            lastExtrusion[move.LayerIndex] = i+1;
        }
        ends = lastExtrusion.ToArray();
        step.Maximum = job.Moves.Count;
        layer.Maximum = Math.Max(1,LayerCount);
        layer.IsEnabled = LayerCount > 1;
        view = new PathView(job.Moves);
        var root = new DockPanel { Margin = new Thickness(8) };
        Content = root;
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        var status = new DockPanel();
        var export = ActionButton("Exportovať G-code…");
        export.IsEnabled = job.ExportAllowed;
        export.Click += (_,_) => Export();
        DockPanel.SetDock(export, Dock.Right);
        status.Children.Add(export);
        string reason = job.Issues.FirstOrDefault(i => i.Blocking)?.Message ?? "Chýbajú dráhy.";
        string state = job.ExportAllowed ? "Kontroly prešli • " + job.Profile.Name : "Export blokovaný • " + reason;
        if (carrier != null) state += " • Náhľad nezahŕňa štart, AMS ani ukončenie z Bambu Studio.";
        status.Children.Add(new TextBlock { Text = state, ToolTip = state, TextWrapping = TextWrapping.Wrap,
            MaxHeight = 38, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = job.ExportAllowed ? Brushes.LightGreen : Brushes.LightSalmon });
        header.Children.Add(status);
        header.Children.Add(new TextBlock { Text = $"Odhad pohybov {times[^1]/60:0.#} min  •  {filament/1000:0.00} m filamentu",
            ToolTip = "Bez ohrevu a zrýchľovania", Foreground = Brushes.LightGray });

        var filters = new WrapPanel();
        header.Children.Add(filters);
        foreach (var (label,brush) in PathView.Roles)
        {
            int index = filters.Children.Count;
            var box = new CheckBox { Content = label, Foreground = brush, Margin = new Thickness(4), FontSize = 12,
                IsChecked = view.IsShown(index) };
            box.Click += (_,_) => view.Filter(index,box.IsChecked == true);
            filters.Children.Add(box);
        }
        var slopes = SlopeSwitch;
        slopes.Content = "Sklon dráhy";
        slopes.Foreground = Brushes.White;
        slopes.Margin = new Thickness(4);
        var legend = new WrapPanel { Visibility = Visibility.Collapsed };
        foreach (var band in PathView.SlopeColors)
            legend.Children.Add(new TextBlock { Text = band.Name, Foreground = band.Color, Margin = new Thickness(4) });
        slopes.Click += (_,_) =>
        {
            legend.Visibility = slopes.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            view.ShowSlope(slopes.IsChecked == true);
        };
        filters.Children.Add(slopes);
        header.Children.Add(legend);
        var footer = new StackPanel();
        DockPanel.SetDock(footer,Dock.Bottom);
        root.Children.Add(footer);
        footer.Children.Add(position);
        footer.Children.Add(progress);
        footer.Children.Add(step);
        var buttons = new WrapPanel();
        footer.Children.Add(buttons);
        buttons.Children.Add(play);
        foreach (double rate in PlaybackRates) speed.Items.Add(rate+"×");
        speed.SelectedIndex = 1;
        buttons.Children.Add(speed);
        var stack = new CheckBox { Content = "3D vrstvy", Foreground = Brushes.White,
            Margin = new Thickness(8,3,8,3), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Zobraziť aj predošlé vrstvy. Pravým tlačidlom myši otáčaj pohľad." };
        stack.Click += (_,_) => view.SetStack(stack.IsChecked == true);
        buttons.Children.Add(stack);
        var fit = ActionButton("Prispôsobiť");
        fit.Click += (_,_) => view.Fit();
        buttons.Children.Add(fit);
        if (job.Issues.FirstOrDefault(i => i.MoveIndex >= 0) is { } problem)
        {
            var jump = ActionButton("Prvý problém");
            jump.ToolTip = problem.Message;
            jump.Click += (_,_) => { Pause(); step.Value = problem.MoveIndex+1; };
            buttons.Children.Add(jump);
        }
        var details = new Expander { Header = job.Gcode.Length == 0 ? "Súradnice • veľký náhľad bez G-code" : "G-code a súradnice", Foreground = Brushes.LightGray, Content = code };
        details.Expanded += (_,_) => ShowCode();
        footer.Children.Add(details);
        DockPanel.SetDock(layer,Dock.Right);
        root.Children.Add(layer);
        root.Children.Add(view);

        step.PreviewMouseDown += (_,_) => Pause();
        step.PreviewKeyDown += (_,_) => Pause();
        step.ValueChanged += (_,_) => UpdatePosition();
        layer.ValueChanged += (_,_) =>
        {
            if (syncing || LayerCount == 0) return;
            Pause();
            if (ends[CurrentLayer-1] != 0)
            {
                if (CurrentMove == ends[CurrentLayer-1]) UpdatePosition();
                else step.Value = ends[CurrentLayer-1];
            }
            else
            {
                position.Text = $"Vrstva {CurrentLayer} / {LayerCount} • bez dráh";
                progress.Text = "Skontroluj model a nastavenia stien.";
                code.Clear();
                view.Show(0,0);
            }
        };
        play.Click += (_,_) => { if (timer.IsEnabled) Pause(); else Start(); };
        timer.Tick += (_,_) => Tick();
        speed.SelectionChanged += (_,_) =>
        {
            if (!timer.IsEnabled) return;
            playStart = times[CurrentMove];
            watch.Restart();
        };
        Unloaded += (_,_) => Pause();
        step.Value = ends.LastOrDefault(job.Moves.Count);
        play.IsEnabled = step.Maximum > 0;
    }

    void UpdatePosition()
    {
        int n = CurrentMove;
        var move = n > 0 ? job.Moves[n-1] : null;
        syncing = true;
        CurrentLayer = (move?.LayerIndex ?? 0)+1;
        syncing = false;
        int first = CurrentLayer > 1 ? ends[CurrentLayer-2] : 0;
        while (first < n && job.Moves[first].LayerIndex < CurrentLayer-1 && move?.LayerIndex >= 0) first++;
        view.Show(first,n);
        var phase = move is null ? "Začiatok" : move.LayerIndex < 0 ? "Čistiaca čiara" :
            move.LayerIndex >= LayerCount ? "Ukončenie" : $"Vrstva {CurrentLayer} / {LayerCount}";
        position.Text = phase + (move is null ? "" : $"    Z {move.To.Z:0.###} mm    {move.Speed:0.#} mm/s");
        progress.Text = $"Pohyb {n:N0} / {job.Moves.Count:N0}    {times[n]/60:0.0} / {times[^1]/60:0.0} min";
        if (code.IsVisible) ShowCode();
    }

    void ShowCode()
    {
        if (CurrentMove == 0) { code.Clear(); return; }
        // Index the original text lazily, without allocating a string per G-code line.
        if (lineStarts is null)
        {
            var offsets = new List<int> { 0 };
            for (int i = 0; i < job.Gcode.Length; i++)
                if (job.Gcode[i] == '\n') offsets.Add(i+1);
            offsets.Add(job.Gcode.Length);
            lineStarts = offsets.ToArray();
        }
        var m = job.Moves[CurrentMove-1];
        var rows = new List<string> { $"X {m.To.X:0.###}    Y {m.To.Y:0.###}    Z {m.To.Z:0.###}    ΔE {m.FilamentDelta:0.######} mm" };
        for (int i = Math.Max(0,m.GcodeLine-2); i < Math.Min(lineStarts.Length-1,m.GcodeLine+1); i++)
            rows.Add((i+1 == m.GcodeLine ? "▶ " : "  ")+(i+1)+"  "+job.Gcode[lineStarts[i]..lineStarts[i+1]].TrimEnd());
        code.Text = string.Join(Environment.NewLine,rows);
    }

    void Export()
    {
        Pause();
        bool package = carrier?.ArchivePath is not null;
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Filter = package ? "Podložka Bambu|*.gcode.3mf|G-code|*.gcode" : "G-code|*.gcode",
            FileName = package ? "B3D_"+carrier!.Printer : "B3D_Native",
            AddExtension = true, DefaultExt = package ? ".gcode.3mf" : ".gcode", OverwritePrompt = true
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            string file = dialog.FileName;
            if (package && dialog.FilterIndex == 1 && file.EndsWith(".gcode.3mf",StringComparison.OrdinalIgnoreCase))
                carrier!.ExportPackage(job,file,File.Exists(file));
            else if ((!package || dialog.FilterIndex == 2) && file.EndsWith(".gcode",StringComparison.OrdinalIgnoreCase))
                job.Export(file,File.Exists(file));
            else throw new InvalidDataException("Prípona súboru musí zodpovedať zvolenému typu exportu.");
            MessageBox.Show("Uložené do " + file,"Export G-code");
        }
        catch (Exception ex) { MessageBox.Show(ex.Message,"Export zlyhal"); }
    }

    void Start()
    {
        if (CurrentMove >= job.Moves.Count || CurrentMove == ends.LastOrDefault()) step.Value = 0;
        playStart = times[CurrentMove];
        watch.Restart();
        play.Content = "Pauza";
        timer.Start();
    }

    public void Pause()
    {
        timer.Stop();
        watch.Stop();
        play.Content = "▶ Prehrať";
    }

    void Tick()
    {
        double target = playStart+watch.Elapsed.TotalSeconds*PlaybackRates[Math.Max(speed.SelectedIndex,0)];
        int at = Array.BinarySearch(times,target);
        step.Value = Math.Clamp(at < 0 ? ~at-1 : at,0,job.Moves.Count);
        if (target >= times[^1]) Pause();
    }

    // Keep the frame proportional to model extrusions. The purge line and parking
    // moves may be far outside a small part and must not dominate its scale.
    sealed class PathView : FrameworkElement
    {
        public static readonly (string Name, Brush Color)[] Roles = {
            ("Vonkajšia stena",Brushes.DeepSkyBlue), ("Vnútorná",Brushes.Turquoise),
            ("Plná výplň",Brushes.Orange), ("Riedka",Brushes.LightGreen), ("Podpery",Brushes.Orchid), ("Kontakt",Brushes.Gold), ("Presuny",Brushes.LightSlateGray)
        };
        public static readonly (string Name, Brush Color)[] SlopeColors = {
            ("0–1°", Brushes.LightSkyBlue), ("1–5°", Brushes.Turquoise), ("5–10°", Brushes.Gold),
            ("10–15°", Brushes.Orange), ("15° a viac", Brushes.Salmon), ("Presuny", Brushes.LightSlateGray)
        };
        bool slope;
        public void ShowSlope(bool enabled) { slope = enabled; Refresh(); }
        readonly bool[] shown = { true,true,true,true,true,true,false };
        readonly IReadOnlyList<B3DPrintMove> moves;
        readonly Rect3D bounds;
        DrawingGroup? previous;
        int first, count;
        bool stack;
        Point anchor;
        Vector pan;
        double yaw, pitch, zoom;
        public int VisibleSegments { get; private set; }

        public PathView(IReadOnlyList<B3DPrintMove> source)
        {
            ClipToBounds = true;
            ToolTip = "Kolieskom priblíž, ľavým tlačidlom posúvaj a v 3D pravým otáčaj.";
            moves = source;
            var box = Rect3D.Empty;
            foreach (var m in moves)
            {
                if (m.LayerIndex < 0 || m.Kind != B3DMotionKind.Extrude) continue;
                box.Union(new Point3D(m.From.X,m.From.Y,m.From.Z));
                box.Union(new Point3D(m.To.X,m.To.Y,m.To.Z));
            }
            bounds = box.IsEmpty ? new(0,0,0,1,1,1) : box;
            Fit();
            SizeChanged += (_,_) => Refresh();
        }

        public void SetStack(bool enabled) { stack = enabled; Fit(); }
        public bool IsShown(int index) => shown[index];
        public void Filter(int index,bool enabled) { shown[index] = enabled; Refresh(); }
        public void Fit()
        {
            yaw = stack ? Math.PI/5 : 0;
            pitch = stack ? Math.PI/6 : Math.PI/2;
            zoom = 1;
            pan = new Vector();
            Refresh();
        }

        void Refresh() { previous = null; InvalidateVisual(); }
        public void Show(int start,int end)
        {
            if (start != first) previous = null;
            first = start;
            count = end;
            InvalidateVisual();
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            anchor = e.GetPosition(this);
            CaptureMouse();
        }
        protected override void OnMouseUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!IsMouseCaptured) return;
            Point next = e.GetPosition(this);
            var delta = next-anchor;
            if (stack && e.RightButton == MouseButtonState.Pressed)
            {
                yaw += delta.X*.01;
                pitch = Math.Clamp(pitch+delta.Y*.01,0,Math.PI/2);
            }
            else pan += delta;
            anchor = next;
            Refresh();
        }
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            zoom = Math.Clamp(zoom*(e.Delta > 0 ? 1.15 : 1/1.15),0.05,30);
            e.Handled = true;
            Refresh();
        }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            VisibleSegments = 0;
            if (count == 0 || ActualWidth < 32 || ActualHeight < 32) return;
            double ca = Math.Cos(yaw), sa = Math.Sin(yaw), se = Math.Sin(pitch), ce = Math.Cos(pitch);
            double width = bounds.SizeX*Math.Abs(ca)+bounds.SizeY*Math.Abs(sa);
            double height = (bounds.SizeX*Math.Abs(sa)+bounds.SizeY*Math.Abs(ca))*se+bounds.SizeZ*ce;
            double scale = zoom*Math.Min((ActualWidth-30)/Math.Max(1,width),(ActualHeight-30)/Math.Max(1,height));
            Point Project(B3DPosition p)
            {
                double x = p.X-bounds.X-bounds.SizeX/2, y = p.Y-bounds.Y-bounds.SizeY/2, z = p.Z-bounds.Z-bounds.SizeZ/2;
                return new Point(ActualWidth*.5+pan.X+scale*(x*ca-y*sa),
                    ActualHeight*.5+pan.Y-scale*((x*sa+y*ca)*se+z*ce));
            }
            if (stack && first > 0)
            {
                if (previous is null)
                {
                    previous = new DrawingGroup { Opacity = .38 };
                    using (var context = previous.Open()) DrawMoves(context,0,first,Project);
                    previous.Freeze();
                }
                dc.DrawDrawing(previous);
            }
            VisibleSegments = DrawMoves(dc,first,count,Project);
            var head = moves[count-1];
            dc.DrawEllipse(Brushes.OrangeRed,new Pen(Brushes.White,1),Project(head.To),4,4);
        }

        int DrawMoves(DrawingContext dc,int start,int end,Func<B3DPosition,Point> project)
        {
            int segments = 0;
            var palette = slope ? SlopeColors : Roles;
            var paths = new StreamGeometry[palette.Length];
            var contexts = new StreamGeometryContext[palette.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                paths[i] = new StreamGeometry();
                contexts[i] = paths[i].Open();
            }
            for (int i = start; i < end; i++)
            {
                var m = moves[i];
                if (m.Kind is B3DMotionKind.Retract or B3DMotionKind.Unretract) continue;
                int key = m.Kind == B3DMotionKind.Travel ? Roles.Length-1 : (int)m.Role;
                if ((uint)key >= shown.Length || !shown[key]) continue;
                if (slope)
                {
                    var dx = m.To.X - m.From.X;
                    var dy = m.To.Y - m.From.Y;
                    var degrees = Math.Atan2(Math.Abs(m.To.Z-m.From.Z), Math.Sqrt(dx*dx+dy*dy))*180/Math.PI;
                    key = m.Kind == B3DMotionKind.Travel ? palette.Length-1 :
                        degrees switch { <1 => 0, <5 => 1, <10 => 2, <15 => 3, _ => 4 };
                }
                var context = contexts[key];
                context.BeginFigure(project(m.From),false,false);
                context.LineTo(project(m.To),true,false);
                segments++;
            }
            for (int i = paths.Length-1; i >= 0; i--)
            {
                contexts[i].Close();
                paths[i].Freeze();
                dc.DrawGeometry(null,new Pen(palette[i].Color,i == palette.Length-1 ? .8 : 1.6),paths[i]);
            }
            return segments;
        }
    }
}

public sealed class B3DNonplanarPreviewWindow : Window
{
    public B3DNonplanarPreviewWindow(B3DPrintJob job,B3DBambuCarrier? carrier = null)
    {
        Title = "B3D • VO VÝVOJI • náhľad tlače";
        Width = 1150;
        Height = 850;
        MinWidth = 700;
        MinHeight = 550;
        Content = new B3DPrintPreview(job,carrier);
    }
}

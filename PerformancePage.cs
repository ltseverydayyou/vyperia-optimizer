using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Vyperia.Optimizer;

public partial class MainWindow
{
    private const string PerformancePage = "Performance lab";
    private PerformanceSample? performanceSample;
    private (PerformanceSetting Setting,int Current)[] policies = Array.Empty<(PerformanceSetting,int)>();
    private bool performanceAc = true;
    private string performancePreset = "Custom";
    private string performanceCategory = "All";
    private string workloadSearch = "";
    private double[]? performanceBaseline, performanceResult;
    private double? storageResult;
    private bool baselineLoaded;
    private Guid performancePlan;
    private readonly Dictionary<(int,long),(Workload App, ProcessPriorityClass Before, ProcessPriorityClass Target)> temporaryPriorities = new();

    private Task ReadPerformance() => Run(async () =>
    {
        var result=await Task.Run(() =>
        {
            var plan=Native.ActivePlan();
            return (Plan:plan, Policies:PerformanceTuning.Discover(plan,performanceAc), Sample:PerformanceLab.Sample());
        });
        await ReadLocal();
        performancePlan=result.Plan; policies=result.Policies; performanceSample=result.Sample;
        return $"{policies.Length} readable power policies · sampled applications";
    }, "Sampling Windows performance…");

    private void AnimatePage()
    {
        Page.BeginAnimation(OpacityProperty,null);
        Page.RenderTransform = Transform.Identity;
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) return;
        var move = new TranslateTransform(0,7);
        Page.RenderTransform = move;
        var ease = new CubicEase { EasingMode=EasingMode.EaseOut };
        Page.BeginAnimation(OpacityProperty,new DoubleAnimation(.55,1,TimeSpan.FromMilliseconds(190)){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
        move.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(7,0,TimeSpan.FromMilliseconds(220)){EasingFunction=ease});
    }

    private void ShowPerformance()
    {
        if(!baselineLoaded){baselineLoaded=true;LoadPerformanceBaseline();}
        var hero = new Grid { MinHeight=150, ClipToBounds=true };
        hero.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        var artColumn=new ColumnDefinition{Width=new GridLength(.48,GridUnitType.Star)};
        hero.ColumnDefinitions.Add(artColumn);
        var art=TelemetryArtwork();
        Grid.SetColumn(art,1);hero.Children.Add(art);
        hero.SizeChanged+=(_,_) =>
        {
            bool show=hero.ActualWidth>=510;
            artColumn.Width=show?new GridLength(.48,GridUnitType.Star):new GridLength(0);
            art.Visibility=show?Visibility.Visible:Visibility.Collapsed;
        };
        var title=new StackPanel{Margin=new Thickness(9,8,15,8),VerticalAlignment=VerticalAlignment.Center};
        title.Children.Add(Text("SYSTEM / PERFORMANCE",11,"Accent",true));
        title.Children.Add(Text("Make every cycle count.",30,bold:true));
        title.Children.Add(Body("Measured workloads. Native power policies. No one-click miracle boosts."));
        var action=ButtonOf("Sample resources",()=>_ = ReadPerformance(),"Primary");
        action.HorizontalAlignment=HorizontalAlignment.Left; action.Margin=new Thickness(0,12,0,0);
        title.Children.Add(action); hero.Children.Add(title);
        var surface=Shell(hero,"PanelDeep",18);
        surface.CornerRadius=new CornerRadius(3,22,3,22);
        surface.BorderBrush=ColorOf("AccentBorder");
        surface.Background=new LinearGradientBrush(((SolidColorBrush)ColorOf("AccentSoft")).Color,((SolidColorBrush)ColorOf("PanelDeep")).Color,20);
        surface.Margin=new Thickness(0,0,0,15); Page.Children.Add(surface);
        var stats=Cards();
        Meter(stats,"CPU load",performanceSample?.Cpu,"System CPU sample");
        Meter(stats,"RAM load",performanceSample is null?null:(double?)performanceSample.Memory.Load,
            performanceSample is null?"Physical memory":$"{performanceSample.Memory.Available/1073741824d:0.0} GB available");
        Meter(stats,"GPU busiest engine",performanceSample?.Gpu,performanceSample?.Vram is ulong vram?$"{vram/1073741824d:0.00} GB dedicated usage (all adapters)":"GPU counter unavailable on some systems");
        Notice(performancePlan==Guid.Empty?"Active power plan not sampled":"Active power plan: "+Native.PowerName(performancePlan));

        FrameworkElement? policyAnchor=null,appAnchor=null,labAnchor=null;
        Page.Children.Add(Buttons(ButtonOf("Power policies",()=>JumpPerformance(policyAnchor)),ButtonOf("App profiles",()=>JumpPerformance(appAnchor)),ButtonOf("Benchmark",()=>JumpPerformance(labAnchor))));
        SectionTitle("Native power policies"); policyAnchor=(FrameworkElement)Page.Children[Page.Children.Count-1];
        Notice("These are Windows power-plan requests, not overclocks. Firmware, drivers, temperature and power limits remain in charge. Readable settings are not proof that your hardware honors every policy.");
        if(state.RecoveryError is string error) Notice(error,"Danger");
        var selectors=new WrapPanel();
        var supply=new ComboBox{Width=140,ItemsSource=PowerControls.HasBattery?new[]{"Plugged in","Battery"}:new[]{"Plugged in"},SelectedIndex=performanceAc?0:1,Margin=new Thickness(0,0,8,6)};
        supply.SelectionChanged+=(_,_)=>{performanceAc=supply.SelectedIndex==0;_ = ReadPerformance();};
        var preset=new ComboBox{Width=150,ItemsSource=new[]{"Custom","Gaming","Balanced","Efficiency"},SelectedItem=performancePreset,Margin=new Thickness(0,0,8,6)};
        preset.SelectionChanged+=(_,_)=>{performancePreset=(string)preset.SelectedItem;Render();};
        var category=new ComboBox{Width=140,ItemsSource=new[]{"All","Processor","Devices"},SelectedItem=performanceCategory,Margin=new Thickness(0,0,8,6)};
        category.SelectionChanged+=(_,_)=>{performanceCategory=(string)category.SelectedItem;Render();};
        AutomationProperties.SetName(supply,"Power source"); AutomationProperties.SetName(preset,"Performance preset"); AutomationProperties.SetName(category,"Power policy category");
        selectors.Children.Add(supply); selectors.Children.Add(preset); selectors.Children.Add(category); Page.Children.Add(selectors);
        if (policies.Length==0) Notice("Sample resources to discover supported policies for your current plan.");
        else
        {
            var edits=new List<(PerformanceSetting Setting,int Current,ComboBox Picker,CheckBox Select)>();
            var wall=Cards(2);
            foreach (var row in policies.Where(p=>performanceCategory=="All"||p.Setting.Control.Category==performanceCategory))
            {
                var policy=row.Setting; var control=policy.Control; int current=row.Current;
                var panel=new StackPanel();
                var badges=new WrapPanel();
                badges.Children.Add(GuidanceBadge(control.Category=="Processor"?"CPU performance":"Device power","Muted"));
                badges.Children.Add(GuidanceBadge("Situational","Amber","Power policies affect power, heat, responsiveness and battery differently on each PC."));
                panel.Children.Add(badges);
                panel.Children.Add(Text(control.Name,16,bold:true));
                var desc=Text(control.Description,12,"Muted");desc.LineHeight=17;desc.LineStackingStrategy=LineStackingStrategy.BlockLineHeight;desc.Margin=new Thickness(0,4,0,6);panel.Children.Add(desc);
                panel.Children.Add(Text("CURRENT  /  "+control.Display(current),11,"Muted",true));
                var values=PerformanceTuning.AllowedChoices(control);
                if(control.Labels is null) values=values.Where(v=>v%5==0||v==current).ToArray();
                var pick=new ComboBox{Width=180,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=values.Select(v=>new PolicyChoice(v,control.Display(v))).ToArray(),DisplayMemberPath=nameof(PolicyChoice.Label),Margin=new Thickness(0,7,0,8)};
                int target=PerformanceTuning.Preset(control.Key,performancePreset)??current;
                if(!values.Contains(target))target=current;
                pick.SelectedItem=((PolicyChoice[])pick.ItemsSource).First(v=>v.Value==target);
                var check=new CheckBox{Content="Include change",IsChecked=false,IsEnabled=target!=current&&state.RecoveryError is null};
                pick.SelectionChanged+=(_,_)=>{check.IsChecked=false;check.IsEnabled=pick.SelectedItem is PolicyChoice c&&c.Value!=current&&state.RecoveryError is null;};
                AutomationProperties.SetName(pick,control.Name+" target");AutomationProperties.SetName(check,"Select "+control.Name);
                panel.Children.Add(pick);panel.Children.Add(check);
                if(state.Journal.Get(policy.Id) is Backup b)
                {
                    var restore=ButtonOf("Restore original",()=>{if(Confirm("Restore policy?","Restore the original saved value.",new[]{policy.Name},"Restore","shield"))_ = RestorePerformance(b);},"Quiet");
                    restore.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(restore);
                }
                edits.Add((policy,current,pick,check));Card(wall,panel,11);
            }
            var apply=ButtonOf("Review selected policies",()=>
            {
                var chosen=edits.Where(e=>e.Select.IsChecked==true&&e.Picker.SelectedItem is PolicyChoice).Select(e=>(e.Setting,e.Current,Target:((PolicyChoice)e.Picker.SelectedItem).Value)).Where(e=>e.Target!=e.Current).ToArray();
                if(chosen.Length==0){Status("Select the policies you want to apply.");return;}
                if(Confirm("Apply selected power policies?", "Original values are saved in Recovery. Changes affect the selected power source and current plan. If one fails, completed changes are rolled back where possible.",
                    chosen.Select(e=>e.Setting.Control.Name+": "+e.Setting.Control.Display(e.Current)+" → "+e.Setting.Control.Display(e.Target)), "Apply "+chosen.Length+" changes","bolt"))_ = ApplyPerformance(chosen);
            },"Primary");
            var all=ButtonOf("Select changed values",()=>{foreach(var e in edits)if(e.Select.IsEnabled)e.Select.IsChecked=true;});
            Page.Children.Add(Buttons(all,apply));
        }
        SectionTitle("Application workloads","Graphics settings",()=>Go(Power)); appAnchor=(FrameworkElement)Page.Children[Page.Children.Count-1];
        Notice("Choose an individual running desktop app. CPU priority changes last for that process and can be restored. Graphics preference is persistent, backed up, and usually needs an app restart. It cannot force Vulkan or OpenGL. No system processes, forced exits or real-time scheduling.");
        var apps=new StackPanel{Margin=new Thickness(0,10,0,5)};
        var search=SearchBox("Find running apps",workloadSearch,v=>{workloadSearch=v;DrawWorkloads();});
        Page.Children.Add(SearchField(search,"Find running apps"));
        Page.Children.Add(apps);
        DrawWorkloads();
        void DrawWorkloads()
        {
            apps.Children.Clear();
            if(performanceSample is null){apps.Children.Add(Body("Sample resources first."));return;}
            var rows=performanceSample.Apps.Where(a=>Contains(a.Name,workloadSearch)||Contains(a.Path,workloadSearch)).Take(12).ToArray();
            foreach(var app in rows)
            {
                var line=new StackPanel();var top=new StackPanel{Orientation=Orientation.Horizontal};
                top.Children.Add(AppMark(AppIcons.FileIcon(app.Path),"box"));
                var names=new StackPanel();names.Children.Add(Text(app.Name+"   /   "+app.Id,14,bold:true));names.Children.Add(Body($"{app.Cpu:0.0}% CPU · {app.Ram/1048576d:0} MB · {app.Priority}"));top.Children.Add(names);line.Children.Add(top);
                var options=new WrapPanel{Margin=new Thickness(0,9,0,0)};
                var priority=ButtonOf("Foreground boost",()=>_ = AdjustPriority(app,ProcessPriorityClass.AboveNormal)); priority.IsEnabled=app.Priority is ProcessPriorityClass.Normal or ProcessPriorityClass.BelowNormal;
                var efficient=ButtonOf("Background priority",()=>_ = AdjustPriority(app,ProcessPriorityClass.BelowNormal));efficient.IsEnabled=app.Priority is ProcessPriorityClass.Normal or ProcessPriorityClass.AboveNormal;
                options.Children.Add(priority);options.Children.Add(efficient);
                if(temporaryPriorities.ContainsKey((app.Id,app.Start)))options.Children.Add(ButtonOf("Restore priority",()=>_ = RestorePriority(app)));
                options.Children.Add(ButtonOf("GPU preference",()=>SelectApplicationGpu(app)));
                foreach(Button btn in options.Children)btn.Margin=new Thickness(0,0,6,6);
                line.Children.Add(options);var border=Shell(line,"Panel",11);border.CornerRadius=new CornerRadius(2,10,10,2);border.Margin=new Thickness(0,0,0,7);apps.Children.Add(border);
            }
            if(rows.Length==0)apps.Children.Add(Body("No matching desktop processes."));
            else if(performanceSample.Apps.Length>12)apps.Children.Add(Body("Showing up to 12 matching processes. Search by app name to find others."));
        }

        SectionTitle("Measured benchmark"); labAnchor=(FrameworkElement)Page.Children[Page.Children.Count-1];
        var lab=new StackPanel();lab.Children.Add(Body("Short local SHA-256 CPU and memory-copy workloads, median of three trials. Running this temporarily uses CPU and memory; it is not a gaming FPS benchmark."));
        if(performanceResult is not null)
        {
            lab.Children.Add(Text($"CPU hashing   {performanceResult[0]:0} MiB/s     ·     Memory copy   {performanceResult[1]:0} MiB/s",16,bold:true));
            if(performanceBaseline is not null)lab.Children.Add(Body($"Compared to saved baseline: CPU {100*(performanceResult[0]/performanceBaseline[0]-1):+0.0;-0.0;0.0}% · memory {100*(performanceResult[1]/performanceBaseline[1]-1):+0.0;-0.0;0.0}%"));
        }
        lab.Children.Add(Buttons(ButtonOf("Run benchmark",()=>_ = Run(async()=>{performanceResult=await Task.Run(PerformanceLab.Benchmark);return "Benchmark finished";},"Measuring CPU and memory…"),"Primary"),
            ButtonOf("Save baseline",SavePerformanceBaseline),ButtonOf("Measure storage",()=>_ = Run(async()=>{storageResult=await Task.Run(PerformanceLab.StorageBenchmark);return "Storage measurement finished";},"Writing and flushing a temporary 32 MiB test file…"))));
        if(storageResult.HasValue)lab.Children.Add(Body($"Sequential temporary-file write and flush: {storageResult:0} MiB/s (32 MiB; not a full drive benchmark)."));
        Full(lab);
    }

    // Artwork is an original vector illustration, not fabricated live telemetry.
    // All coordinates sit inside a dedicated, responsive viewbox.
    private FrameworkElement TelemetryArtwork()
    {
        var canvas=new Canvas{Width=240,Height=138,ClipToBounds=true,IsHitTestVisible=false};
        var frame=new System.Windows.Shapes.Rectangle
        {
            Width=228,Height=126,RadiusX=10,RadiusY=10,Stroke=ColorOf("AccentBorder"),StrokeThickness=1,
            Fill=ColorOf("PanelDeep"),Opacity=.9
        };
        Canvas.SetLeft(frame,6);Canvas.SetTop(frame,6);canvas.Children.Add(frame);
        var plot=new System.Windows.Shapes.Rectangle{Width=198,Height=78,RadiusX=5,RadiusY=5,Stroke=ColorOf("Stroke"),StrokeThickness=1};
        Canvas.SetLeft(plot,21);Canvas.SetTop(plot,38);canvas.Children.Add(plot);
        void Stroke(string points,string color,double width,double opacity)
        {
            canvas.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(points),Stroke=ColorOf(color),StrokeThickness=width,Opacity=opacity,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round});
        }
        Stroke("M25,57 H215 M25,77 H215 M25,97 H215 M58,42 V112 M97,42 V112 M136,42 V112 M175,42 V112", "Stroke",.8,.65);
        var fill=new System.Windows.Shapes.Path{Data=Geometry.Parse("M25,94 L49,94 L67,68 L85,91 L105,91 L124,49 L144,83 L165,69 L186,93 L215,93 V112 H25 Z"),Fill=ColorOf("Accent"),Opacity=.09};
        canvas.Children.Add(fill);
        Stroke("M25,94 L49,94 L67,68 L85,91 L105,91 L124,49 L144,83 L165,69 L186,93 L215,93","Accent",2.3,.85);
        Stroke("M31,23 H73 M81,23 H101","Accent",3,.75);
        Stroke("M197,22 H210","Muted",2,.55);
        foreach(var p in new[]{new Point(124,49),new Point(165,69)})
        {
            var dot=new System.Windows.Shapes.Ellipse{Width=6,Height=6,Fill=ColorOf("AccentHover"),Stroke=ColorOf("PanelDeep"),StrokeThickness=1};
            Canvas.SetLeft(dot,p.X-3);Canvas.SetTop(dot,p.Y-3);canvas.Children.Add(dot);
        }
        return new Viewbox{Child=canvas,Stretch=Stretch.Uniform,MaxWidth=242,MaxHeight=139,
            Margin=new Thickness(10,4,0,4),HorizontalAlignment=HorizontalAlignment.Right,
            VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
    }

    private void JumpPerformance(FrameworkElement? element)
    {
        if(element is null)return;
        Scroll.ScrollToVerticalOffset(Math.Max(0,element.TranslatePoint(new Point(0,0),Page).Y+Page.Margin.Top-5));
    }
    private string BaselinePath=>Path.Combine(recovery.Folder,"performance-baseline.txt");
    private void LoadPerformanceBaseline()
    {
        try
        {
            if(!File.Exists(BaselinePath))return;
            var raw=File.ReadAllText(BaselinePath).Split(',');
            if(raw.Length==2&&raw.All(v=>double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double n)&&n>0&&!double.IsInfinity(n)))
                performanceBaseline=raw.Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray();
        }
        catch(Exception ex){AppLog.Write("Read benchmark baseline",ex);}
    }
    private void SavePerformanceBaseline()
    {
        if(performanceResult is null){Status("Run a benchmark first.");return;}
        string? temp=null;
        try
        {
            Directory.CreateDirectory(recovery.Folder);temp=BaselinePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,string.Join(",",performanceResult.Select(v=>v.ToString("R",CultureInfo.InvariantCulture))));
            if(File.Exists(BaselinePath))File.Replace(temp,BaselinePath,null);else File.Move(temp,BaselinePath);
            performanceBaseline=(double[])performanceResult.Clone();Render();Status("Benchmark baseline saved.");
        }
        catch(Exception ex){AppLog.Write("Save benchmark baseline",ex);Status(ex.Message,"Danger");}
        finally{if(temp is not null&&File.Exists(temp))File.Delete(temp);}
    }

    private sealed class PolicyChoice
    {
        internal PolicyChoice(int value,string label){Value=value;Label=label;}
        public int Value{get;}
        public string Label{get;}
    }
    private void Meter(Panel grid,string title,double? value,string detail)
    {
        var panel=new StackPanel();panel.Children.Add(Text(title,12,"Muted",true));panel.Children.Add(Text(value.HasValue?$"{value:0}%":"—",28,bold:true));
        panel.Children.Add(new ProgressBar{Minimum=0,Maximum=100,Value=value??0,Height=5,Foreground=ColorOf("Accent"),Background=ColorOf("PanelDeep"),Margin=new Thickness(0,7,0,7)});
        panel.Children.Add(Body(detail));Card(grid,panel,14);
    }
    private Task ApplyPerformance((PerformanceSetting Setting,int Current,int Target)[] chosen)=>Run(async()=>
    {
        int count;
        try { count=await Task.Run(()=>
        {
            if(Native.ActivePlan()!=performancePlan)throw new InvalidOperationException("The active plan changed. Sample again.");
            foreach(var item in chosen)if(!item.Setting.Read().Equals(SavedValue.Number(item.Current)))throw new InvalidOperationException("A policy changed after your scan. Sample again.");
            var applied=new List<(PerformanceSetting Setting,int Current,int Target)>();
            try
            {
                foreach(var e in chosen.OrderBy(e=>e.Setting.Control.Key.StartsWith("min") && e.Target<e.Current || e.Setting.Control.Key.StartsWith("max") && e.Target>e.Current ? 0 : 1))
                {
                    recovery.Apply(e.Setting,SavedValue.Number(e.Target),SavedValue.Number(e.Current));
                    applied.Add(e);
                }
                return applied.Count;
            }
            catch(Exception failure)
            {
                var errors=new List<string>();
                foreach(var e in applied.AsEnumerable().Reverse())
                    try{recovery.Apply(e.Setting,SavedValue.Number(e.Current),SavedValue.Number(e.Target));}catch(Exception ex){errors.Add(e.Setting.Control.Name+": "+ex.Message);}
                throw new InvalidOperationException(failure.Message+(errors.Count==0?" Completed changes rolled back.":" Some changes require Recovery: "+string.Join("; ",errors)),failure);
            }
        }); } finally {
        await ReadLocal();
        performancePlan=Native.ActivePlan();
        policies=await Task.Run(()=>PerformanceTuning.Discover(performancePlan,performanceAc)); }
        return $"{count} policies updated and verified";
    },"Applying and verifying power policies…");
    private Task RestorePerformance(Backup backup)=>Run(async()=>
    {
        if(Catalog.Resolve(backup.Id) is not Setting setting)throw new InvalidOperationException("Unavailable policy.");
        await Task.Run(()=>recovery.Restore(setting));await ReadLocal();
        policies=await Task.Run(()=>PerformanceTuning.Discover(performancePlan,performanceAc));return "Original policy restored";
    },"Restoring policy…");
    private Task AdjustPriority(Workload app,ProcessPriorityClass target)
    {
        if(!Confirm("Change app priority?","This affects only this running process until it exits. No real-time priority or system services.",new[]{app.Name+": "+app.Priority+" → "+target},"Change priority","bolt"))return Task.CompletedTask;
        return Run(async()=>
        {
            var before=await Task.Run(()=>PerformanceLab.SetPriority(app,app.Priority,target));var key=(app.Id,app.Start);
            if(temporaryPriorities.TryGetValue(key,out var existing))before=existing.Before;
            if(before==target)temporaryPriorities.Remove(key);else temporaryPriorities[key]=(app,before,target);
            performanceSample=await Task.Run(PerformanceLab.Sample);return "Process priority verified";
        },"Changing selected application…");
    }
    private Task RestorePriority(Workload app)=>Run(async()=>
    {
        if(!temporaryPriorities.TryGetValue((app.Id,app.Start),out var prior))return "No temporary change to restore.";
        await Task.Run(()=>PerformanceLab.SetPriority(app,prior.Target,prior.Before));temporaryPriorities.Remove((app.Id,app.Start));
        performanceSample=await Task.Run(PerformanceLab.Sample);return "Original priority restored";
    },"Restoring selected application…");
    private void RestoreTemporaryPriorities()
    {
        foreach(var entry in temporaryPriorities.Values)
            try{PerformanceLab.SetPriority(entry.App,entry.Target,entry.Before);}catch(Exception ex){AppLog.Write("Temporary priority restore",ex);}
        temporaryPriorities.Clear();
    }
    private void SelectApplicationGpu(Workload app)
    {
        gpuExe=app.Path;Go(Power);_ = Refresh();
    }
}

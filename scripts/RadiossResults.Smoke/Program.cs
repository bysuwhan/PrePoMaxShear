using System;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using CaeGlobals;
using CaeResults;
using PrePoMax;

static class ResultsSmoke
{
    [STAThread]
    static int Main(string[] args)
    {
        var path = Path.GetFullPath(args[0]);
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        SettingsContainer.IsSaveDisabled = true;
        SettingsContainer.OverrideFileName = Path.GetFullPath("test-settings.json");
        File.WriteAllText(SettingsContainer.OverrideFileName, "{}");
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        var options = new CommandLineOptions { ShowGui="No", Overwrite="No", Rpc="Off", ExitAfterRegeneration="Yes",
            NoSettingsSave=true, OnPrompt="Fail", WorkDirectory=AppContext.BaseDirectory };
        using var form = new FrmMain(options);
        var watch = Stopwatch.StartNew();
        void Until(Func<bool> condition)
        {
            while (!condition())
            {
                Application.DoEvents();
                Thread.Sleep(15);
                if (watch.Elapsed.TotalSeconds > 75) throw new TimeoutException("Results UI");
            }
        }
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        object Member(string name) => typeof(FrmMain).GetField(name,flags).GetValue(form);
        try
        {
            form.Show();
            Until(() => (bool)Member("_startupCompleted"));
            Console.WriteLine("Main initialized");
            var controller = form.Controller;
            var pmx = (ToolStripMenuItem)Member("_pmxItem");
            var fork = (ToolStripMenuItem)Member("_pmxshItem");
            var mode = (ToolStripStatusLabel)Member("_modeLabel");
            var units = (ToolStripStatusLabel)Member("tsslUnitSystem");
            void CheckMode(bool or)
            {
                if (pmx.Checked == or || fork.Checked != or || mode.Text != (or ? "Mode: PMXSH" : "Mode: PMX") ||
                    mode.Owner.Items.IndexOf(mode) != mode.Owner.Items.IndexOf(units) + 1 ||
                    mode.BorderSides != ToolStripStatusLabelBorderSides.Left)
                    throw new Exception("Project mode status or menu");
            }
            CheckMode(false);
            fork.PerformClick();
            CheckMode(true);
            pmx.PerformClick();
            CheckMode(false);
            var jobName = Path.GetFileName(path)[..^4];
            var job = new CaeJob.AnalysisJob(jobName, "starter_win64.exe", "", Path.GetDirectoryName(path))
                { FEMSolver = CaeJob.FEMSolverEnum.OpenRadioss };
            controller.Jobs.Add(jobName,job);

            typeof(FrmMain).GetMethod("ShowRadiossAnimation",flags).Invoke(form,
                new object[]{Path.GetDirectoryName(path),Path.GetFileName(path)[..^4],null});
            Until(() => !form.IsStateOpening() && controller.CurrentResult?.Radioss != null);
            CheckMode(true);
            string blocked = null;
            using (var closeDialog = new System.Windows.Forms.Timer { Interval = 100 })
            {
                closeDialog.Tick += (_, _) =>
                {
                    var modal = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Modal);
                    if (modal == null) return;
                    blocked = modal.Controls.OfType<TextBox>().FirstOrDefault()?.Text;
                    modal.Close();
                };
                closeDialog.Start();
                pmx.PerformClick();
            }
            if (blocked == null || !blocked.Contains(jobName)) throw new Exception("Missing blocker");
            CheckMode(true);
            Console.WriteLine("Project mode menu, status and blocked conversion passed");
            var result = controller.CurrentResult;
            if (result.UnitSystem.UnitSystemType != UnitSystemType.MM_TON_S_C) throw new Exception("Starter units");
            Console.WriteLine($"{controller.CurrentView} {controller.CurrentFieldData.Name} scale={controller.GetScale()}");
            if (controller.CurrentFieldData.Name != "PLASTIC_STRAIN" || controller.GetScale()!=1 || controller.CurrentView.ToString()!="Results")
                throw new Exception("Wrong initial field or scale");
            var vtk = (vtkControl.vtkControl)Member("_vtk");
            form.ClientSize = new System.Drawing.Size(1560,980);
            form.SetStandardView("Isometric",false);
            form.SetZoomToFit(false);
            form.ArrangeVisibleArrowWidgets();
            vtk.RenderToPNG(args[1]);
            var animation = Member("_frmAnimation");
            animation.GetType().GetMethod("PrepareForm").Invoke(animation, new object[]{form,controller});
            form.SetAnimationFrame(0,false);
            Console.WriteLine("Frame " + controller.CurrentFieldData.StepIncrementId);
            if(controller.CurrentFieldData.StepIncrementId != 1) throw new Exception("First frame");
            form.SetAnimationFrame(result.Radioss.Count-1,false);
            if(controller.CurrentFieldData.StepIncrementId != result.Radioss.Count) throw new Exception("Last frame");
            Console.WriteLine("Playback passed");
            ((Form)animation).Show();
            ((Form)animation).Hide();
            form.SelectFieldOutputComponent("DISP","ALL");
            form.SetFieldData("DISP","ALL");
            ((ToolStripComboBox)Member("tscbStepAndIncrement")).SelectedItem = "1, 2";
            if (controller.CurrentFieldData.Name != "DISP" || controller.CurrentFieldData.StepIncrementId != 2)
                throw new Exception($"Field change {controller.CurrentFieldData.Name} {controller.CurrentFieldData.StepIncrementId}");
            form.SelectFieldOutputComponent("PLASTIC_STRAIN","PEEQ");
            form.SetFieldData("PLASTIC_STRAIN","PEEQ");
            ((ToolStripComboBox)Member("tscbStepAndIncrement")).SelectedItem = "1, "+result.Radioss.Count;
            var part = result.Mesh.Parts.Values.First(p => p.Visible);
            var volume = controller.GetVolumeGridData(part.Name,-1);
            if (volume.Cells.Ids.Length != result.Radioss.Frame(result.Radioss.Count).States.Count(v => v == 1))
                throw new Exception("Deleted elements in volume grid");
            controller.CreateSectionView(result.Mesh.BoundingBox.GetCenter(),new double[]{1,0,0},false,System.Drawing.Color.Empty,false,false);
            controller.RemoveSectionView();
            Console.WriteLine("Field switch and section passed");
            var list = (ListBox)Member("_viewList");
            void Call(string method, params object[] data) => typeof(FrmMain).GetMethod(method,flags).Invoke(form,data);
            void Switch(int i) => list.SelectedIndex = i;
            if (list.Items.Count != 1 || list.Text != "Step-1-result") throw new Exception("Initial view " + list.Text);
            form.SetStandardView("Front",false);
            Call("DuplicateResultView");
            if (list.Items.Count != 2 || list.SelectedIndex != 1) throw new Exception("Duplicate");
            var section = list.Parent;
            var search = section.Parent.Controls["stbResults"];
            var tree = section.Parent.Controls["cltvResults"];
            if (search.Top != 0 || search.Bottom > tree.Top || tree.Bottom > section.Top ||
                section.Bottom != section.Parent.ClientSize.Height || list.Left != 0 || list.Bottom != section.Height ||
                list.Width != section.Width || list.Top != ((SplitContainer)Member("splitContainer1")).SplitterWidth ||
                section.Controls.OfType<Label>().Any() || section.BackColor == list.BackColor ||
                list.ClientSize.Height < list.ItemHeight*2 || !search.Visible || !list.Visible)
                throw new Exception($"Layout {search.Bounds} {list.Bounds} {tree.Bounds}");
            Console.WriteLine($"Search, tree, section, list {search.Bounds} {tree.Bounds} {section.Bounds} {list.Bounds}");
            using (var preview = new System.Drawing.Bitmap(section.Width,section.Height))
            {
                section.DrawToBitmap(preview,section.ClientRectangle);
                preview.Save(Path.ChangeExtension(args[1],"views.png"));
            }
            form.SelectFieldOutputComponent("VON_MISES","MISES");
            form.SetFieldData("VON_MISES","MISES");
            form.SelectStepAndIncrement(1,3);
            form.SetDeformationType(DeformationScaleFactorTypeEnum.UserDefined);
            form.SetDeformationFactor(2);
            form.SetStandardView("Top",false);
            var palette = controller.Settings;
            palette.Post.ColorSpectrum.Type = vtkControl.vtkColorSpectrumType.Viridis;
            palette.Post.ColorSpectrum.SetUserMinMax(3,123);
            palette.Post.ColorSpectrum.MinMaxType = vtkControl.vtkColorSpectrumMinMaxType.Manual;
            controller.Settings = palette;
            part.Color = System.Drawing.Color.FromArgb(90,part.Color);
            var other = result.Mesh.Parts.Values.First(p=>p!=part);
            bool originalVisibility = other.Visible;
            other.Visible = !originalVisibility;
            form.GetViewParameters(out _,out _,out var top,out _);
            controller.CreateSectionView(result.Mesh.BoundingBox.GetCenter(),new double[]{1,0,0},false,System.Drawing.Color.Empty,false,false);
            Switch(0);
            form.GetViewParameters(out _,out _,out var front,out _);
            if (!top.SequenceEqual(front) || other.Visible != originalVisibility) throw new Exception("Camera or part visibility");
            if (controller.CurrentResult != result || controller.CurrentFieldData.Name != "PLASTIC_STRAIN" ||
                controller.CurrentFieldData.StepIncrementId != 3 || part.Color.A == 90 || controller.GetSectionViewPlane()!=null ||
                controller.GetScale() != 1) throw new Exception("First view " + controller.CurrentFieldData.Name);
            Switch(1);
            form.GetViewParameters(out _,out _,out var restored,out _);
            var colors = controller.Settings.Post.ColorSpectrum;
            if (!top.SequenceEqual(restored) || other.Visible == originalVisibility ||
                colors.Type != vtkControl.vtkColorSpectrumType.Viridis || colors.MinUserValue != 3 || colors.MaxUserValue != 123)
                throw new Exception($"Camera, visibility or spectrum {colors.Type} {colors.MinUserValue} {colors.MaxUserValue}");
            if (controller.CurrentFieldData.Name != "VON_MISES" || part.Color.A != 90 ||
                controller.GetSectionViewPlane()==null || controller.GetScale() != 2)
                throw new Exception($"Second view {controller.CurrentFieldData.Name} alpha={part.Color.A} scale={controller.GetScale()}");
            list.ContextMenuStrip.Show(list,0,list.Height);
            var actions = list.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().ToArray();
            if (actions.Length != 4) throw new Exception("Unexpected result view actions");
            actions.Single(item => item.CheckOnClick).PerformClick();
            list.ContextMenuStrip.Close();
            form.SelectStepAndIncrement(1,4);
            Switch(0);
            if (controller.CurrentFieldData.StepIncrementId != 3) throw new Exception("Independent increment " + controller.CurrentFieldData.StepIncrementId);
            Switch(1);
            if (controller.CurrentFieldData.StepIncrementId != 4) throw new Exception("Independent increment restore");
            Console.WriteLine("Result views passed");
            var settings = controller.Settings;
            settings.General.SaveResultsInPmx = true;
            form.Controller.Settings = settings;
            string saved = Path.Combine(AppContext.BaseDirectory, "integration-"+Guid.NewGuid().ToString("N")+".pmxsh");
            try
            {
                controller.SaveToPmx(saved);
                form.Open(saved,controller.Open);
                if (list.Items.Count != 2 || list.SelectedIndex != 1 || controller.CurrentFieldData.Name != "VON_MISES" ||
                    controller.GetSectionViewPlane()==null) throw new Exception("View restore");
                Switch(0);
                if (controller.CurrentFieldData.Name != "PLASTIC_STRAIN") throw new Exception("Saved view");
                Call("DeleteResultView");
                if (list.Items.Count != 1) throw new Exception("Delete");
                if (controller.CurrentFieldData.Name != "VON_MISES") throw new Exception("Remaining view");
                if (controller.CurrentResult?.Radioss?.Count != result.Radioss.Count ||
                    !controller.CurrentResult.Radioss.IsEmbedded ||
                    controller.CurrentResult.Radioss.Frame(1).Surfaces[0].Length != result.Radioss.Frame(1).Surfaces[0].Length ||
                    !controller.CurrentResult.GetHistory().Sets.ContainsKey("OpenRadioss"))
                    throw new Exception("Reload");
                controller.DrawResults(false);
                Console.WriteLine("Project round trip passed");
                Call("DuplicateResultView");
                form.SelectFieldOutputComponent("VON_MISES","MISES");
                form.SetFieldData("VON_MISES","MISES");
                var loaded = controller.CurrentResult;
                job = controller.GetJob(jobName);
                var status = typeof(CaeJob.AnalysisJob).GetField("_jobStatus",flags);
                status.SetValue(job,CaeJob.JobStatus.Failed);
                form.UpdateAnalysisProgress(jobName,CaeJob.JobStatus.Failed);
                Application.DoEvents();
                if (loaded!=controller.CurrentResult) throw new Exception("Replaced failed solve");
                var run = Directory.CreateTempSubdirectory("view-run-");
                var frame = Path.Combine(run.FullName,Path.GetFileName(path));
                try
                {
                    File.Copy(path,frame);
                    typeof(CaeJob.AnalysisJob).GetField("_radiossDirectory",flags).SetValue(job,run.FullName);
                    status.SetValue(job,CaeJob.JobStatus.OK);
                    watch.Restart();
                    form.UpdateAnalysisProgress(jobName,CaeJob.JobStatus.OK);
                    Until(() => !form.IsStateOpening() && controller.CurrentResult!=loaded);
                    if (controller.CurrentResult.Radioss.Count!=1 || controller.AllResults.Count!=1 ||
                        controller.CurrentFieldData.Name!="VON_MISES" || list.Items.Count!=2 || list.SelectedIndex!=1)
                        throw new Exception("Automatic refresh");
                    Console.WriteLine("Job status refresh passed");
                    controller.ClearResults();
                }
                finally { File.Delete(frame); run.Delete(); }
                controller.Model.StepCollection.AddStep(new CaeModel.StaticStep("Load"),false);
                controller.Model.StepCollection.AddStep(new CaeModel.StaticStep("Unload"),false);
                void LoadSteps(int count)
                {
                    var test = new FeResults("test.frd", result.UnitSystem);
                    var nodes = result.Mesh.Nodes.Keys.Select((n,i) => (n,i)).ToDictionary(x => x.n,x => x.i);
                    test.SetMesh(result.Mesh,nodes);
                    for (int id=1; id<=2; id++)
                    for (int i=1; i<=count; i++)
                    {
                        var field = new Field("DISP") { DataType=DataTypeEnum.Vector };
                        foreach (string component in new[]{"ALL","D1","D2","D3"})
                            field.AddComponent(component,new float[nodes.Count],component=="ALL");
                        test.AddField(new FieldData("DISP") { StepId=id,StepIncrementId=i,Time=(float)i/count,
                            StepType=StepTypeEnum.Static,GlobalIncrementId=(id-1)*count+i },field);
                    }
                    form.Open("test.frd",(_,_)=>controller.SetResults(test));
                }
                LoadSteps(3);
                if (list.Items.Count!=1 || list.Text!="Unload-result" ||
                    controller.CurrentFieldData.StepId!=2 || controller.CurrentFieldData.StepIncrementId!=3)
                    throw new Exception("Step names " + string.Join(", ",list.Items.Cast<object>()));
                Call("DuplicateResultView");
                if (list.Items.Count!=2 || list.Text!="Unload-result (2)") throw new Exception("Duplicate");
                form.SelectStepAndIncrement(1,2);
                form.SelectFieldOutputComponent("DISP","D2");
                form.SetFieldData("DISP","D2");
                LoadSteps(6);
                if (list.Items.Count!=2 || controller.CurrentFieldData.Component!="D2" ||
                    controller.CurrentFieldData.StepIncrementId!=4 || controller.CurrentFieldData.StepId!=1)
                    throw new Exception($"Rerun {list.Items.Count} {controller.CurrentFieldData.Component} {controller.CurrentFieldData.StepIncrementId}");
                Switch(0);
                if (controller.CurrentFieldData.Component=="D2") throw new Exception("Original view changed");
                controller.RenameStep("Unload","Press");
                if (list.Items[0].ToString()!="Press-result" || !list.Items[1].ToString().StartsWith("Press-"))
                    throw new Exception("Rename step");
                Console.WriteLine("Two steps and rerun passed");
            }
            finally { if(File.Exists(saved)) File.Delete(saved); }
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}

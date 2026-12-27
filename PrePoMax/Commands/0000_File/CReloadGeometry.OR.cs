using CaeGlobals;
using PrePoMax.Python.Journal;

namespace PrePoMax.Commands
{
    [PmxType(10990)]
    internal sealed class CReloadGeometry : PreprocessCommand, IFileDependentCommand, ICommandWithDialog
    {
        [PmxKey(0)] private string _fileName;
        public string FileName { get => _fileName; set => _fileName = value; }

        public CReloadGeometry(string fileName) : base("Reload geometry")
        {
            _fileName = Tools.GetLocalPath(fileName);
        }

        public override bool Execute(Controller receiver)
        {
            receiver.ReloadGeometry(Tools.GetGlobalPath(_fileName));
            return true;
        }

        public bool ExecuteWithDialog(Controller receiver)
        {
            string file = receiver.GetFileNameToImport(UiText.Get("Reload Geometry..."), false);
            if (file != null) _fileName = Tools.GetLocalPath(file);
            return Execute(receiver);
        }

        public override string GetCommandString() => base.GetCommandString() + _fileName;

        public override void ToPython(PythonJournalWriter writer)
        {
            writer.Statement(writer.Call("pmx", "reload_geometry", writer.Path(Tools.GetGlobalPath(_fileName))));
            writer.CountEmittedCommand();
        }
    }
}

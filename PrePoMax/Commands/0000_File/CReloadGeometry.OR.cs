using CaeGlobals;
using PrePoMax.Python.Journal;

namespace PrePoMax.Commands
{
    [PmxType(10990)]
    internal sealed class CReloadGeometry : PreprocessCommand, IFileDependentCommand, ICommandWithDialog
    {
        [PmxKey(0)] private string _fileName;
        [PmxKey(1)] private string[] _partMap;
        [PmxKey(2)] private string[] _removeParts;
        [System.NonSerialized] private bool _review;
        public string FileName { get => _fileName; set => _fileName = value; }

        public CReloadGeometry(string fileName, string[] partMap, string[] removeParts, bool review) : base("Reload geometry")
        {
            _fileName = Tools.GetLocalPath(fileName);
            _partMap = partMap;
            _removeParts = removeParts;
            _review = review;
        }

        public override bool Execute(Controller receiver)
        {
            bool result = receiver.ReloadGeometry(Tools.GetGlobalPath(_fileName), _review, ref _partMap, ref _removeParts);
            _review = false;
            return result;
        }

        public bool ExecuteWithDialog(Controller receiver)
        {
            string file = receiver.GetFileNameToImport(UiText.Get("Reload Geometry..."), false);
            if (file == null) return false;
            string previous = _fileName;
            _fileName = Tools.GetLocalPath(file);
            _review = true;
            try
            {
                if (Execute(receiver)) return true;
                _fileName = previous;
                return false;
            }
            catch { _fileName = previous; throw; }
            finally { _review = false; }
        }

        public override string GetCommandString() => base.GetCommandString() + _fileName;

        public override void ToPython(PythonJournalWriter writer)
        {
            string path = writer.Path(Tools.GetGlobalPath(_fileName));
            writer.Statement(_partMap == null ? writer.Call("pmx", "reload_geometry", path)
                : writer.Call("pmx", "reload_geometry", path, writer.Value(_partMap), writer.Value(_removeParts)));
            writer.CountEmittedCommand();
        }
    }
}

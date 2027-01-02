using System.Collections.Generic;
using ORE.ConsistEditor.Models;

namespace ORE.ConsistEditor.Services
{
    public sealed class ConsistUndoRedoStack
    {
        private readonly Stack<ConsistSnapshot> _undo = new Stack<ConsistSnapshot>();
        private readonly Stack<ConsistSnapshot> _redo = new Stack<ConsistSnapshot>();

        public bool CanUndo => _undo.Count > 0;
        public bool CanRedo => _redo.Count > 0;

        public void Record(Consist consist)
        {
            if (consist == null) return;
            _undo.Push(consist.CaptureSnapshot());
            _redo.Clear();
        }

        public bool Undo(Consist consist)
        {
            if (consist == null || _undo.Count == 0) return false;
            _redo.Push(consist.CaptureSnapshot());
            consist.RestoreSnapshot(_undo.Pop());
            return true;
        }

        public bool Redo(Consist consist)
        {
            if (consist == null || _redo.Count == 0) return false;
            _undo.Push(consist.CaptureSnapshot());
            consist.RestoreSnapshot(_redo.Pop());
            return true;
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
        }
    }
}

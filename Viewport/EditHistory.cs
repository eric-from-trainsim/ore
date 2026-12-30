// ORE - Other Route Editor
// File: Viewport/EditHistory.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-16 01:28 UTC  Created. Undo / Redo history of editor actions (Edit > Undo, Edit > Redo). Each entry is a
//                         whole action with its own Undo and Redo, so later actions (paste = add objects, cut =
//                         delete objects) can go in the same history. First action: changing an object's file name,
//                         position, rotation or static flags (ObjectEditAction).
//   2026-12-16 01:38 UTC  ObjectState.Deleted and DeleteAction (Edit > Delete, undoable).
//   2026-12-16 02:04 UTC  RaiseAction (mouse wheel raise / lower of several objects, extendable); EditHistory.IsLast().
//   2026-12-16 21:18 UTC  ObjectState keeps a car spawner's CarFrequency, CarAvSpeed and ORTSListName (Edit window).
//   2026-12-17 00:07 UTC  ForestValues: a forest's TreeTexture, ScaleRange, Area, Population and TreeSize, kept in
//                         ObjectState (Edit window). Open Rails' ScaleRange / Area / TreeSize have read-only fields, so
//                         new values are put in through reflection.
//   2026-12-17 00:38 UTC  RaiseAction takes a verb ("move" for mouse and keyboard moves of the selection).

//   2026-12-18 14:13 UTC  P3: GroupAction and EditHistory.CombineLast (several steps undone as one, e.g. replacing a dynamic track).
//   2026-12-19 22:45 UTC  P4: ObjectState keeps a signal's SignalSubObj and SignalUnits (heads turned on / off in place, undoable).
//   2026-12-20 16:53 UTC  User rule: names, keys and file names compare case-insensitively (no case-sensitive lookups).
//   2026-12-20 16:57 UTC  SameAs is change detection, so file / list names compare exactly again: a case-only rename is an edit and is saved.
//   2026-12-22 19:58 UTC  ObjectState.Fields: other edited .w fields (WorldFields).
//   2026-12-23 11:17 UTC  Debug output hooks (DebugLog).
//   2026-12-25 02:59 UTC  User: comments reworded (no code change).
using System.Collections.Generic;
using System.Linq;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    /// <summary>The editable values of a .w object at one moment.</summary>
    public sealed class ObjectState
    {
        public string FileName;
        public uint StaticFlags;
        /// <summary>The detail level Open Rails uses: the Tr_Watermark the object is under.</summary>
        public int DetailLevel;
        public float X, Y, Z;
        /// <summary>The object's original 3 x 3 matrix (kept as it was read), or null.</summary>
        public Matrix3x3 Matrix;
        public bool HasQDirection;
        public float QA, QB, QC, QD;
        /// <summary>The object is deleted (Edit > Delete).</summary>
        public bool Deleted;
        /// <summary>Car spawner values (CarSpawnerObj only).</summary>
        public bool IsCarSpawner;
        public float CarFrequency, CarAvSpeed;
        public string ListName;
        /// <summary>Forest values (ForestObj only), or null.</summary>
        public ForestValues Forest;
        /// <summary>P4: signal heads (SignalObj only): SignalSubObj and the SignalUnits (sub-object, TrItem id), or null.</summary>
        public uint SignalSubObj;
        public (int Sub, uint Item)[] SignalUnits;
        /// <summary>Other edited fields (WorldFields), or null.</summary>
        public System.Collections.Generic.Dictionary<string, string> Fields;

        public static ObjectState Capture(WorldObject w)
        {
            var state = new ObjectState { FileName = w.FileName, StaticFlags = w.StaticFlags, DetailLevel = w.StaticDetailLevel, Matrix = w.Matrix3x3, Fields = WorldFields.Of(w) };
            if (w is SignalObj signal)
            {
                state.SignalSubObj = signal.SignalSubObj;
                state.SignalUnits = SignalUnitsHelper.Read(signal);
            }
            if (w is ForestObj forest)
                state.Forest = ForestValues.Read(forest);
            if (w is CarSpawnerObj spawner)
            {
                state.IsCarSpawner = true;
                state.CarFrequency = spawner.CarFrequency;
                state.CarAvSpeed = spawner.CarAvSpeed;
                state.ListName = spawner.ListName;
            }
            if (w.Position != null)
            {
                state.X = w.Position.X;
                state.Y = w.Position.Y;
                state.Z = w.Position.Z;
            }
            if (w.QDirection != null)
            {
                state.HasQDirection = true;
                state.QA = w.QDirection.A;
                state.QB = w.QDirection.B;
                state.QC = w.QDirection.C;
                state.QD = w.QDirection.D;
            }
            return state;
        }

        public void RestoreTo(WorldObject w)
        {
            WorldFields.Set(w, Fields);
            w.FileName = FileName;
            w.StaticFlags = StaticFlags;
            w.StaticDetailLevel = DetailLevel;
            if (w.Position != null)
            {
                w.Position.X = X;
                w.Position.Y = Y;
                w.Position.Z = Z;
            }
            w.Matrix3x3 = Matrix;
            w.QDirection = HasQDirection ? new STFQDirectionItem(new TWorldDirection(QA, QB, QC, QD)) : null;
            if (IsCarSpawner && w is CarSpawnerObj spawner)
            {
                spawner.CarFrequency = CarFrequency;
                spawner.CarAvSpeed = CarAvSpeed;
                spawner.ListName = ListName;
            }
            if (Forest != null && w is ForestObj forest)
                Forest.ApplyTo(forest);
            if (SignalUnits != null && w is SignalObj signal)
            {
                signal.SignalSubObj = SignalSubObj;
                SignalUnitsHelper.Write(signal, SignalUnits);
            }
        }

        public bool SameAs(ObjectState other)
        {
            return other != null && Deleted == other.Deleted && string.Equals(FileName, other.FileName, System.StringComparison.Ordinal) && StaticFlags == other.StaticFlags && DetailLevel == other.DetailLevel
                && X == other.X && Y == other.Y && Z == other.Z
                && ReferenceEquals(Matrix, other.Matrix) && HasQDirection == other.HasQDirection
                && (!HasQDirection || (QA == other.QA && QB == other.QB && QC == other.QC && QD == other.QD))
                && IsCarSpawner == other.IsCarSpawner
                && (!IsCarSpawner || (CarFrequency == other.CarFrequency && CarAvSpeed == other.CarAvSpeed && string.Equals(ListName, other.ListName, System.StringComparison.Ordinal)))
                && (Forest == null ? other.Forest == null : Forest.SameAs(other.Forest))
                && WorldFields.Same(Fields, other.Fields)
                && SignalSubObj == other.SignalSubObj && SignalUnitsHelper.Same(SignalUnits, other.SignalUnits);
        }
    }

    /// <summary>P4: read / write a SignalObj's SignalUnits (Open Rails' classes have read-only fields, set by reflection).</summary>
    public static class SignalUnitsHelper
    {
        public static (int Sub, uint Item)[] Read(SignalObj signal) =>
            signal.SignalUnits?.Units?.Select(u => (u.SubObj, u.TrItem)).ToArray() ?? new (int, uint)[0];

        public static void Write(SignalObj signal, (int Sub, uint Item)[] units)
        {
            var list = (SignalUnits)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(SignalUnits));
            var array = new SignalUnit[units.Length];
            var subField = typeof(SignalUnit).GetField("SubObj");
            var itemField = typeof(SignalUnit).GetField("TrItem");
            for (var i = 0; i < units.Length; i++)
            {
                var u = (SignalUnit)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(SignalUnit));
                subField.SetValue(u, units[i].Sub);
                itemField.SetValue(u, units[i].Item);
                array[i] = u;
            }
            typeof(SignalUnits).GetField("Units").SetValue(list, array);
            signal.SignalUnits = list;
        }

        public static bool Same((int Sub, uint Item)[] a, (int Sub, uint Item)[] b) =>
            a == null ? b == null : b != null && a.SequenceEqual(b);
    }

    /// <summary>The forest values ORE can edit (in file order: TreeTexture, ScaleRange, Area, Population, TreeSize).</summary>
    public sealed class ForestValues
    {
        public string TreeTexture;
        public float ScaleMin, ScaleMax;
        public float AreaX, AreaZ;
        public int Population;
        public float TreeWidth, TreeHeight;

        public static ForestValues Read(ForestObj forest)
        {
            return new ForestValues
            {
                TreeTexture = forest.TreeTexture,
                ScaleMin = forest.scaleRange?.Minimum ?? 1,
                ScaleMax = forest.scaleRange?.Maximum ?? 1,
                AreaX = forest.forestArea?.X ?? 0,
                AreaZ = forest.forestArea?.Z ?? 0,
                Population = forest.Population,
                TreeWidth = forest.treeSize?.Width ?? 0,
                TreeHeight = forest.treeSize?.Height ?? 0,
            };
        }

        public void ApplyTo(ForestObj forest)
        {
            forest.TreeTexture = TreeTexture;
            forest.Population = Population;
            forest.scaleRange = Make<ForestObj.ScaleRange>(("Minimum", ScaleMin), ("Maximum", ScaleMax));
            forest.forestArea = Make<ForestObj.ForestArea>(("X", AreaX), ("Z", AreaZ));
            forest.treeSize = Make<ForestObj.TreeSize>(("Width", TreeWidth), ("Height", TreeHeight));
        }

        /// <summary>A new instance of an Open Rails value class whose fields are read-only and constructor internal.</summary>
        static T Make<T>(params (string Field, float Value)[] values)
        {
            var result = (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
            foreach (var (field, value) in values)
                typeof(T).GetField(field).SetValue(result, value);
            return result;
        }

        public bool SameAs(ForestValues other)
        {
            return other != null && TreeTexture == other.TreeTexture && ScaleMin == other.ScaleMin && ScaleMax == other.ScaleMax
                && AreaX == other.AreaX && AreaZ == other.AreaZ && Population == other.Population
                && TreeWidth == other.TreeWidth && TreeHeight == other.TreeHeight;
        }
    }

    /// <summary>One undoable editor action.</summary>
    public interface IEditAction
    {
        /// <summary>Shown in the Edit menu, e.g. "change TrackObj 12".</summary>
        string Description { get; }
        void Undo();
        void Redo();
    }

    /// <summary>An object's file name, position, rotation or flags were changed.</summary>
    public sealed class ObjectEditAction : IEditAction
    {
        readonly ObjectSelection Selection;
        readonly EditorObject Object;
        readonly ObjectState Before, After;

        public ObjectEditAction(ObjectSelection selection, EditorObject obj, ObjectState before, ObjectState after)
        {
            Selection = selection;
            Object = obj;
            Before = before;
            After = after;
        }

        public string Description => "change " + Object.Kind + " " + Object.Source.UID;
        public void Undo() => Selection.SetState(Object, Before);
        public void Redo() => Selection.SetState(Object, After);
    }

    /// <summary>Objects were deleted.</summary>
    public sealed class DeleteAction : IEditAction
    {
        readonly ObjectSelection Selection;
        readonly List<EditorObject> Objects;

        public DeleteAction(ObjectSelection selection, List<EditorObject> objects)
        {
            Selection = selection;
            Objects = objects;
        }

        public string Description => Objects.Count == 1 ? "delete " + Objects[0].Kind + " " + Objects[0].Source.UID : "delete " + Objects.Count + " objects";
        public void Undo() => Selection.SetDeleted(Objects, false);
        public void Redo() => Selection.SetDeleted(Objects, true);
    }

    /// <summary>Selected objects raised or lowered with the mouse wheel; following wheel turns extend it.</summary>
    public sealed class RaiseAction : IEditAction
    {
        readonly ObjectSelection Selection;
        readonly List<EditorObject> Objects;
        readonly List<ObjectState> Before;
        List<ObjectState> After;

        readonly string Verb;

        public RaiseAction(ObjectSelection selection, List<EditorObject> objects, List<ObjectState> before, List<ObjectState> after, string verb = "raise/lower")
        {
            Verb = verb;
            Selection = selection;
            Objects = objects;
            Before = before;
            After = after;
        }

        public bool SameObjects(List<EditorObject> objects)
        {
            if (objects.Count != Objects.Count)
                return false;
            for (var i = 0; i < objects.Count; i++)
                if (!ReferenceEquals(objects[i], Objects[i]))
                    return false;
            return true;
        }

        public void Extend(List<ObjectState> after) => After = after;

        public string Description => Objects.Count == 1 ? Verb + " " + Objects[0].Kind + " " + Objects[0].Source.UID : Verb + " " + Objects.Count + " objects";

        public void Undo()
        {
            for (var i = 0; i < Objects.Count; i++)
                Selection.SetState(Objects[i], Before[i]);
        }

        public void Redo()
        {
            for (var i = 0; i < Objects.Count; i++)
                Selection.SetState(Objects[i], After[i]);
        }
    }

    /// <summary>Several actions done together, undone together (last first).</summary>
    public sealed class GroupAction : IEditAction
    {
        readonly List<IEditAction> Actions;
        public GroupAction(string description, List<IEditAction> actions) { Description = description; Actions = actions; }
        public string Description { get; }
        public void Undo() { for (var i = Actions.Count - 1; i >= 0; i--) Actions[i].Undo(); }
        public void Redo() { foreach (var a in Actions) a.Redo(); }
    }

    /// <summary>The undo and redo stacks (used on the UI thread).</summary>
    public static class EditHistory
    {
        static readonly List<IEditAction> UndoStack = new List<IEditAction>();
        static readonly List<IEditAction> RedoStack = new List<IEditAction>();
        const int MaxActions = 500;

        public static bool CanUndo => UndoStack.Count > 0;
        public static bool IsLast(IEditAction action) => UndoStack.Count > 0 && ReferenceEquals(UndoStack[UndoStack.Count - 1], action);
        public static bool CanRedo => RedoStack.Count > 0;
        public static string UndoDescription => CanUndo ? UndoStack[UndoStack.Count - 1].Description : "";
        public static string RedoDescription => CanRedo ? RedoStack[RedoStack.Count - 1].Description : "";

        /// <summary>Add an action that has just been done; clears the redo list.</summary>
        public static void Done(IEditAction action)
        {
            if (ORE.DebugLog.On) ORE.DebugLog.Write("edit", action.Description);
            UndoStack.Add(action);
            if (UndoStack.Count > MaxActions)
                UndoStack.RemoveAt(0);
            RedoStack.Clear();
        }

        /// <summary>Make the last count actions one undo step.</summary>
        public static void CombineLast(int count, string description)
        {
            if (count < 2 || UndoStack.Count < count) return;
            var actions = UndoStack.GetRange(UndoStack.Count - count, count);
            UndoStack.RemoveRange(UndoStack.Count - count, count);
            UndoStack.Add(new GroupAction(description, actions));
        }

        /// <summary>How many actions are on the undo stack (to combine what a tool did).</summary>
        public static int Count => UndoStack.Count;

        public static bool Undo()
        {
            if (!CanUndo)
                return false;
            var action = UndoStack[UndoStack.Count - 1];
            UndoStack.RemoveAt(UndoStack.Count - 1);
            if (ORE.DebugLog.On) ORE.DebugLog.Write("edit", "undo " + action.Description);
            action.Undo();
            RedoStack.Add(action);
            return true;
        }

        public static bool Redo()
        {
            if (!CanRedo)
                return false;
            var action = RedoStack[RedoStack.Count - 1];
            RedoStack.RemoveAt(RedoStack.Count - 1);
            if (ORE.DebugLog.On) ORE.DebugLog.Write("edit", "redo " + action.Description);
            action.Redo();
            UndoStack.Add(action);
            return true;
        }
    }
}

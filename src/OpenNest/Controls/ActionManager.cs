using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Action = OpenNest.Actions.Action;

namespace OpenNest.Controls
{
    internal class ActionManager
    {
        private readonly PlateView view;
        private Action currentAction;
        private Action previousAction;

        public ActionManager(PlateView view)
        {
            this.view = view;
        }

        public Action CurrentAction => currentAction;

        public void SetAction(Type type)
        {
            var action = Activator.CreateInstance(type, view) as Action;
            if (action == null)
                return;

            if (currentAction != null)
            {
                if (
                    type == typeof(Actions.ActionSelect)
                    && !(currentAction is Actions.ActionSelect)
                    && currentAction.ResumeOnEscape
                )
                    previousAction = currentAction;
                else
                    previousAction = null;

                // Only Select's selection is real parts; Clone selects previews that are not on the plate.
                var kept = action.KeepsSelection && currentAction is Actions.ActionSelect
                    ? new SelectionSnapshot(view.Selection)
                    : null;
                currentAction.CancelAction();
                currentAction.DisconnectEvents();
                currentAction = null;
                kept?.Restore(view);
            }

            currentAction = action;
            RefreshStatus();
        }

        /// <summary>
        /// The selection held across a switch to an action that keeps it, since ending
        /// the old action (Select's cancel) deselects everything.
        /// </summary>
        private sealed class SelectionSnapshot
        {
            private readonly List<LayoutPart> parts;
            private readonly List<CutOffs.CutOff> cutOffs;

            public SelectionSnapshot(SelectionManager selection)
            {
                parts = selection.SelectedParts.ToList();
                cutOffs = selection.SelectedCutOffs.ToList();
            }

            public void Restore(PlateView view)
            {
                var selection = view.Selection;
                if (selection.SelectedParts.Count > 0 || selection.SelectedCutOffs.Count > 0)
                    return;
                if (parts.Count == 0 && cutOffs.Count == 0)
                    return;

                foreach (var part in parts)
                {
                    part.IsSelected = true;
                    selection.SelectedParts.Add(part);
                }
                selection.SelectedCutOffs.AddRange(cutOffs);
                selection.NotifySelectionChanged();
                view.Invalidate();
            }
        }

        public void SetAction(Type type, params object[] args)
        {
            if (currentAction != null)
            {
                previousAction = null;
                currentAction.CancelAction();
                currentAction.DisconnectEvents();
                currentAction = null;
            }

            Array.Resize(ref args, args.Length + 1);
            for (var i = args.Length - 2; i >= 0; i--)
                args[i + 1] = args[i];
            args[0] = view;

            var action = Activator.CreateInstance(type, args) as Action;
            if (action == null)
                return;

            currentAction = action;
            RefreshStatus();
        }

        public void ProcessEscapeKey()
        {
            if (currentAction.IsBusy())
                currentAction.CancelAction();
            else if (currentAction is Actions.ActionSelect && previousAction != null)
                RestorePreviousAction();
            else
                view.SetAction(typeof(Actions.ActionSelect));
        }

        /// <summary>
        /// Ends the current action at the user's explicit request (for example a
        /// side panel's Close button). Unlike Escape, the ended action is not kept
        /// for a later Escape to restore.
        /// </summary>
        public void EndAction()
        {
            SetAction(typeof(Actions.ActionSelect));
            previousAction = null;
        }

        public void RestorePreviousAction()
        {
            var action = previousAction;
            previousAction = null;

            currentAction.CancelAction();
            currentAction.DisconnectEvents();

            action.ConnectEvents();
            currentAction = action;

            RefreshStatus();
        }

        public void OnPlateChanged()
        {
            if (currentAction == null || !currentAction.SurvivesPlateChange)
                view.SetAction(typeof(Actions.ActionSelect));
            else
                currentAction.OnPlateChanged();
        }

        public void Cleanup()
        {
            if (currentAction != null)
            {
                currentAction.CancelAction();
                currentAction.DisconnectEvents();
                currentAction = null;
            }
        }

        /// <summary>Shows the current action's name and hint in the status bar.</summary>
        public void RefreshStatus()
        {
            var name = GetDisplayName(currentAction.GetType());
            var hint = currentAction.Hint;
            view.Status = string.IsNullOrEmpty(hint) ? name : $"{name}: {hint}";
        }

        private string GetDisplayName(Type type)
        {
            var attributes = type.GetCustomAttributes(true);
            foreach (var attr in attributes)
            {
                if (attr is DisplayNameAttribute displayNameAttr)
                    return displayNameAttr.DisplayName;
            }
            return type.Name;
        }
    }
}

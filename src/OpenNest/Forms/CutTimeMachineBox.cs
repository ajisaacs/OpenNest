using System;
using System.Collections.Generic;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Forms
{
    /// <summary>
    /// Chooses which machine's acceleration limits time the cut, or none for full speed
    /// everywhere. Remembers the choice; until one is made, the first machine is used.
    /// </summary>
    internal sealed class CutTimeMachineBox : ComboBox
    {
        public CutTimeMachineBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            Width = 200;

            var choices = CutTimeMachineChoice.For(MachineSettings.LoadMachines());
            foreach (var choice in choices)
                Items.Add(choice);

            SelectedIndex = CutTimeMachineChoice.SavedIndex(choices, Properties.Settings.Default.CutTimeMachine);
        }

        /// <summary>The remembered machine, the first one until a choice is saved, or null for full speed.</summary>
        public static MachineConfig SavedMachine(IEnumerable<MachineConfig> machines) =>
            SavedCutTimeSettings.ChooseMachine(machines, Properties.Settings.Default.CutTimeMachine);

        public MachineConfig Machine => (SelectedItem as CutTimeMachineChoice)?.Machine;

        /// <summary>The chosen machine's limits in <paramref name="units"/>, or null for full speed.</summary>
        public MotionProfile GetMotion(Units units) => CutTimeMachineChoice.Motion(Machine, units);

        public void SaveChoice()
        {
            Properties.Settings.Default.CutTimeMachine = SavedCutTimeSettings.MachineChoice(Machine);
            Properties.Settings.Default.Save();
        }
    }
}

using System;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Finds a nest's machine configuration (process rates, acceleration and leads) as the desktop
    /// does: the nest server's shared machines in Database mode, else this PC's. Read only: it
    /// never writes a machine file.
    /// </summary>
    public sealed class MachineLookup
    {
        private readonly Func<NestMachine, MachineConfig> find;

        public MachineLookup(Func<NestMachine, MachineConfig> find)
        {
            this.find = find ?? throw new ArgumentNullException(nameof(find));
        }

        /// <summary>The configuration of <paramref name="machine"/>, or null when none is assigned or found.</summary>
        public MachineConfig Find(NestMachine machine) => machine == null ? null : find(machine);

        /// <summary>The desktop's machines, from storage.json and this PC's settings, read on each use.</summary>
        public static MachineLookup Load() =>
            From(new MachineSettingsSource(SharedSettingsSource.FromStorageFile(),
                new MachineUserSettingsFile(UserSettingsFile.DefaultPath)));

        /// <summary>
        /// Finds machines in <paramref name="machines"/> without writing any
        /// (<see cref="MachineSettingsSource.FindSavedMachine"/>): unlike the desktop, a PC with no
        /// machines is not given the built-in one.
        /// </summary>
        public static MachineLookup From(MachineSettingsSource machines)
        {
            ArgumentNullException.ThrowIfNull(machines);
            return new MachineLookup(machines.FindSavedMachine);
        }
    }
}

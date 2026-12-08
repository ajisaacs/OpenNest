using System;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Finds a nest's machine configuration (process rates, acceleration and leads) as the desktop
    /// does: the nest server's shared machines in Database mode, else this PC's. Read only.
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
        public static MachineLookup Load()
        {
            var machines = new MachineSettingsSource(SharedSettingsSource.FromStorageFile(),
                new MachineUserSettingsFile(UserSettingsFile.DefaultPath));
            return new MachineLookup(machines.FindMachine);
        }
    }
}

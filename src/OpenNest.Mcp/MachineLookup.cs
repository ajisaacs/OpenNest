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
        private readonly Func<MachineConfig, Nest, MachineConfig> link;

        /// <param name="find">Finds a machine's configuration.</param>
        /// <param name="link">Gives it the rates of the process the nest is cut with; null leaves it as saved.</param>
        public MachineLookup(Func<NestMachine, MachineConfig> find, Func<MachineConfig, Nest, MachineConfig> link = null)
        {
            this.find = find ?? throw new ArgumentNullException(nameof(find));
            this.link = link ?? ((machine, _) => machine);
        }

        /// <summary>
        /// The configuration of <paramref name="nest"/>'s machine for reading its rates from, or
        /// null when none is assigned or found.
        /// </summary>
        public MachineConfig Find(Nest nest) =>
            nest?.Machine == null || find(nest.Machine) is not { } machine ? null : link(machine, nest);

        /// <summary>
        /// Finds machines in <paramref name="machines"/> without writing any
        /// (<see cref="MachineSettingsSource.FindSavedMachine"/>): unlike the desktop, a PC with no
        /// machines is not given the built-in one.
        /// </summary>
        public static MachineLookup From(MachineSettingsSource machines)
        {
            ArgumentNullException.ThrowIfNull(machines);
            return new MachineLookup(machine => machines.FindSavedMachine(machine), machines.LinkedMachine);
        }
    }
}

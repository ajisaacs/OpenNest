namespace OpenNest.Estimating;

/// <summary>
/// How a machine's table is fed, which decides how much sheet handling holds up the machine.
/// See docs/nest-estimates.md.
/// </summary>
public enum MachineTableType
{
    /// <summary>
    /// Two pallets with a shuttle: the operator loads and unloads one while the other cuts
    /// (<see cref="PalletIdle"/>). The default.
    /// </summary>
    TwoPallet,

    /// <summary>
    /// One table and no pallet changer: the machine waits through every load and unload
    /// (<see cref="SingleTableIdle"/>).
    /// </summary>
    SingleTable,
}

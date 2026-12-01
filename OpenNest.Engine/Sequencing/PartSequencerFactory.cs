using System;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Thermal;

namespace OpenNest.Engine.Sequencing
{
    public static class PartSequencerFactory
    {
        /// <param name="thermal">
        /// The sheet's material and thickness, which only <see cref="SequenceMethod.HeatAware"/>
        /// reads; without them it orders by travel alone.
        /// </param>
        public static IPartSequencer Create(SequenceParameters parameters, ThermalParameters thermal = null)
        {
            return parameters.Method switch
            {
                SequenceMethod.RightSide => new RightSideSequencer(),
                SequenceMethod.LeftSide => new LeftSideSequencer(),
                SequenceMethod.BottomSide => new BottomSideSequencer(),
                SequenceMethod.EdgeStart => new EdgeStartSequencer(),
                SequenceMethod.LeastCode => new LeastCodeSequencer(),
                SequenceMethod.Advanced => new AdvancedSequencer(parameters),
                SequenceMethod.HeatAware => new HeatAwareSequencer(parameters, thermal),
                _ => throw new NotSupportedException(
                    $"Sequence method '{parameters.Method}' is not supported."
                ),
            };
        }
    }
}

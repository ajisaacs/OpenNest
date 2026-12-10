using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC
{
    public static class RapidEnumerator
    {
        /// <summary>
        /// One rapid. <paramref name="HeadRaised"/> marks travel made with the head raised: a rapid,
        /// or the arrival of a sub-program call, directly after a <see cref="HeadRaise"/> marker,
        /// as <see cref="CutSimulationStep.HeadRaised"/> reads it.
        /// </summary>
        public readonly record struct Segment(Vector From, Vector To, bool HeadRaised = false);

        /// <summary>
        /// Enumerates plate rapids in cutting order, advancing through all cutting
        /// motions before connecting to the next part (including scrap cutoffs).
        /// </summary>
        public static List<Segment> Enumerate(IEnumerable<Part> parts)
        {
            var results = new List<Segment>();
            var pos = Vector.Zero;

            foreach (var part in parts)
                pos = AppendProgram(part.Program, part.Location, pos, results);

            return results;
        }

        public static List<Segment> Enumerate(Program pgm, Vector basePos, Vector startPos)
        {
            var results = new List<Segment>();
            AppendProgram(pgm, basePos, startPos, results);
            return results;
        }

        private static Vector AppendProgram(Program pgm, Vector basePos, Vector startPos, List<Segment> results)
        {
            // The head never travels to a display perimeter's tail.
            pgm = DisplayPerimeterTail.WithoutTail(pgm);
            // Draw the approach to the first rapid destination, or to the program
            // origin when it starts cutting without a rapid. Only an initial rapid
            // (or call arrival) is already represented by this approach; a later
            // first rapid must remain visible. Walk starts at the program origin,
            // so an incremental initial rapid is not applied twice.
            var firstPierce = FirstPiercePoint(pgm, basePos);
            results.Add(new Segment(startPos, firstPierce, FirstRapidRaised(pgm)));

            var pos = basePos;
            Walk(pgm, basePos, ref pos, skipFirst: StartsWithRapidOrCall(pgm), results);
            // The last rapid ends at a pierce, not necessarily the final tool position.
            return pos;
        }

        private static Vector FirstPiercePoint(Program pgm, Vector basePos)
        {
            for (var i = 0; i < pgm.Length; i++)
            {
                if (pgm[i] is SubProgramCall call && call.Program != null)
                    return FirstPiercePoint(call.Program, basePos + call.Offset);

                if (pgm[i] is Motion motion)
                    return motion is RapidMove ? motion.EndPoint + basePos : basePos;
            }
            return basePos;
        }

        // Whether the program's first travel (its first rapid, or a call's arrival) is marked raised;
        // a call's arrival is also raised when the sub-program marks its own first rapid.
        private static bool FirstRapidRaised(Program pgm)
        {
            for (var i = 0; i < pgm.Length; i++)
            {
                var marked = i > 0 && HeadRaise.IsMarker(pgm[i - 1]);
                if (pgm[i] is SubProgramCall { Program: { } sub })
                    return marked || FirstRapidRaised(sub);
                if (pgm[i] is Motion motion)
                    return motion is RapidMove && marked;
            }
            return false;
        }

        private static bool StartsWithRapidOrCall(Program pgm)
        {
            for (var i = 0; i < pgm.Length; i++)
            {
                if (pgm[i] is SubProgramCall { Program: not null })
                    return true;
                if (pgm[i] is Motion motion)
                    return motion is RapidMove;
            }
            return false;
        }

        private static void Walk(
            Program pgm,
            Vector basePos,
            ref Vector pos,
            bool skipFirst,
            List<Segment> results
        )
        {
            var skipped = !skipFirst;

            for (var i = 0; i < pgm.Length; ++i)
            {
                var code = pgm[i];
                var marked = i > 0 && HeadRaise.IsMarker(pgm[i - 1]);

                if (code is SubProgramCall { Program: { } program } call)
                {
                    var holeBase = basePos + call.Offset;
                    var firstPierce = FirstPiercePoint(program, holeBase);

                    if (!skipped)
                        skipped = true;
                    else
                        results.Add(new Segment(pos, firstPierce, marked || FirstRapidRaised(program)));

                    var subPos = holeBase;
                    Walk(program, holeBase, ref subPos, skipFirst: StartsWithRapidOrCall(program), results);
                    pos = subPos;
                }
                else if (code is Motion motion)
                {
                    var endpt =
                        pgm.Mode == Mode.Incremental
                            ? motion.EndPoint + pos
                            : motion.EndPoint + basePos;

                    if (code.Type == CodeType.RapidMove)
                    {
                        if (!skipped)
                            skipped = true;
                        else
                            results.Add(new Segment(pos, endpt, marked));
                    }

                    pos = endpt;
                }
            }
        }
    }
}

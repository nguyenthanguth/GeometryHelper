using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// Finds the blocks of a drawing that insert themselves, directly or through other blocks, as AutoCAD's AUDIT walks them
    /// ("Blocks are self referencing"): each block in the order of the table is walked depth first along its INSERTs in the
    /// order they stand, and an INSERT of a block on the path walked closes a loop.
    /// </summary>
    internal static class DxfBlockLoops
    {
        /// <summary>An INSERT of a block, standing in a block of the drawing.</summary>
        internal sealed class Edge
        {
            internal Edge(int to, DxfBlockReference reference)
            {
                To = to;
                Reference = reference;
            }

            /// <summary>The index of the block the INSERT places.</summary>
            internal int To { get; }

            /// <summary>The INSERT.</summary>
            internal DxfBlockReference Reference { get; }

            /// <summary>Whether the walk has taken the INSERT out, to go on as AUDIT goes on once it deletes the reference.</summary>
            internal bool Deleted { get; set; }
        }

        /// <summary>One loop found: the blocks of the path from where the walk began to the block that closes it, and the INSERT that closes it.</summary>
        internal sealed class Loop
        {
            internal Loop(List<int> path, int holder, Edge closing)
            {
                Path = path;
                Holder = holder;
                Closing = closing;
            }

            /// <summary>The indices of the blocks on the path, the first where the walk began, and the last the block the closing INSERT places (which stands earlier on the path, or is the last but one itself).</summary>
            internal List<int> Path { get; }

            /// <summary>The index of the block the closing INSERT stands in.</summary>
            internal int Holder { get; }

            /// <summary>The INSERT that places a block already on the path.</summary>
            internal Edge Closing { get; }
        }

        /// <summary>
        /// Walks the blocks and gives the loops found. Where not fixing, a walk from a block stops at the first loop it meets,
        /// so each block that reaches a loop gives one: <c>A</c> and <c>B</c> inserting each other give two, one from each.
        /// Where fixing, the INSERT that closes a loop is taken out of the walk (and marked <see cref="Edge.Deleted"/>) and the
        /// walk goes on, so that each loop is found once and the blocks the loop left alone give none.
        /// </summary>
        /// <param name="edges">For each block, in the order of the table, its INSERTs of blocks of the table in the order they stand.</param>
        /// <param name="fix">Whether the walk takes out the INSERT that closes a loop and goes on.</param>
        /// <returns>The loops, in the order they were found.</returns>
        internal static List<Loop> Find(List<Edge>[] edges, bool fix)
        {
            var loops = new List<Loop>();

            // 1 for a block on the path, 2 for a block walked whole with no loop found from it.
            var state = new byte[edges.Length];
            var blocks = new List<int>();
            var next = new List<int>();

            for (int start = 0; start < edges.Length; start++)
            {
                if (state[start] != 0)
                {
                    continue;
                }

                state[start] = 1;
                blocks.Add(start);
                next.Add(0);
                bool stopped = false;

                while (blocks.Count > 0 && !stopped)
                {
                    int top = blocks.Count - 1;
                    int block = blocks[top];
                    List<Edge> own = edges[block];

                    if (next[top] == own.Count)
                    {
                        state[block] = 2;
                        blocks.RemoveAt(top);
                        next.RemoveAt(top);
                        continue;
                    }

                    Edge edge = own[next[top]++];

                    if (edge.Deleted)
                    {
                        continue;
                    }

                    if (state[edge.To] == 1)
                    {
                        var path = new List<int>(blocks) { edge.To };
                        loops.Add(new Loop(path, block, edge));

                        if (fix)
                        {
                            edge.Deleted = true;
                        }
                        else
                        {
                            stopped = true;
                        }
                    }
                    else if (state[edge.To] == 0)
                    {
                        state[edge.To] = 1;
                        blocks.Add(edge.To);
                        next.Add(0);
                    }
                }

                // A walk that stopped leaves its blocks to be walked again from the blocks that come later, as AUDIT lists the
                // loop from each of them.
                foreach (int block in blocks)
                {
                    state[block] = 0;
                }

                blocks.Clear();
                next.Clear();
            }

            return loops;
        }

        /// <summary>
        /// The name of a block as AUDIT prints it: as it is, except for an anonymous block, whose number is left off
        /// (<c>*U12</c> is printed <c>*U</c>).
        /// </summary>
        internal static string Said(string name)
        {
            if (name.Length == 0 || name[0] != '*')
            {
                return name;
            }

            int end = name.Length;

            while (end > 1 && name[end - 1] >= '0' && name[end - 1] <= '9')
            {
                end--;
            }

            return name.Substring(0, end);
        }
    }
}

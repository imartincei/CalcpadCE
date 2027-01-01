using System;
using System.Collections.Generic;

namespace Calcpad.Core
{
    internal static class HpEigenSolver
    {
        // Breakdown and residual limits, relative to the norm of the operator.
        private const double BreakdownTol = 1e-14;
        private const double ResidualFloor = 1e-15;
        private const double VectorTol = 1e-5; // Eigenvectors are less accurate than eigenvalues.
        private const int MaxShifts = 12;

        internal readonly record struct EigenPair(double Value, double[] Vector);

        private enum Status { Running, Converged, Stalled }

        // The eigenvalue nearest to the end of the spectrum, its error, and the range of the requested ones.
        private readonly record struct Estimate(double Value, double Error, double Span);

        internal static double[][] Lanczos(double[][] A, int eigenCount, bool reverse, double tol, out double[] eigvals)
        {
            var n = A.Length;
            var rnd = new Random(0);
            var scale = GetScale(A);
            if (scale != 1d)
                A = Scale(A, scale);

            var pairs = FindPairs(A, eigenCount, reverse, tol * VectorTol, rnd);
            eigvals = new double[eigenCount];
            var Q = new double[n][];
            for (int i = 0; i < n; ++i)
                Q[i] = new double[eigenCount];

            for (int j = 0; j < eigenCount; ++j)
            {
                eigvals[j] = pairs[j].Value / scale;
                var v = pairs[j].Vector;
                for (int i = 0; i < n; ++i)
                    Q[i][j] = v[i];
            }
            return Q;
        }

        // Prevents overflow and underflow of squares.
        private static double GetScale(double[][] A)
        {
            var max = 0d;
            foreach (var row in A)
                foreach (var d in row)
                    max = Math.Max(max, Math.Abs(d));

            return max is > 1e100 or > 0d and < 1e-100 ? Math.ScaleB(1d, -Math.ILogB(max)) : 1d;
        }

        private static double[][] Scale(double[][] A, double scale)
        {
            var B = new double[A.Length][];
            for (int i = 0; i < A.Length; ++i)
            {
                B[i] = A[i].AsSpan().ToArray();
                Vectorized.Scale(B[i], scale);
            }
            return B;
        }

        // Starts with A and, if it converges slowly or is not accurate enough, goes on with (A - σI)⁻¹.
        private static List<EigenPair> FindPairs(double[][] A, int count, bool reverse, double tol, Random rnd)
        {
            var reach = HpShiftInvert.GetReach(A, out var ratio);
            var plain = new PlainOperator(A);
            var plainSteps = Math.Max(count + 20, ratio / 5);
            var pairs = Solve(plain, [], count, reverse, tol, rnd, plainSteps, out var status, out var isComplete, out var estimate);
            if (status == Status.Converged && (pairs.Count == count || estimate.Span == 0d))
                return AddRepeated(plain, pairs, count, reverse, tol, rnd, isComplete);

            var sign = reverse ? -1d : 1d;
            List<EigenPair> rest = [];
            var found = new List<EigenPair>(count);
            var isFinal = false;
            for (int i = 1; i <= MaxShifts; ++i)
            {
                var inverse = HpShiftInvert.Create(A, reach, sign, estimate.Value, estimate.Error, estimate.Span, found.Count);
                if (inverse is null)
                    break;

                var missing = count - found.Count;
                var maxSteps = isFinal || i == MaxShifts ? int.MaxValue : Math.Max(3 * missing + 30, ratio / 16);
                pairs = Solve(inverse, [], missing, true, tol, rnd, maxSteps, out status, out isComplete, out var next);
                if (status != Status.Running)
                {
                    pairs = AddRepeated(inverse, pairs, missing, true, tol, rnd, isComplete);
                    for (int j = 0; j < pairs.Count; ++j)
                        pairs[j] = pairs[j] with { Value = inverse.GetEigenvalue(pairs[j].Value) };

                    var accurate = i < MaxShifts ? inverse.CountAccurate(pairs, tol) : missing;
                    rest = pairs.GetRange(accurate, missing - accurate);
                    found.AddRange(pairs.GetRange(0, accurate));
                    if (rest.Count == 0)
                        return found;

                    // Values that are much smaller than the previous ones need their own shift.
                    var start = rest[0].Value;
                    estimate = new(start, 100d * ResidualFloor * Math.Abs(start - inverse.Shift), Math.Abs(rest[^1].Value - start));
                    continue;
                }
                var value = inverse.GetEigenvalue(next.Value);
                var last = inverse.GetEigenvalue(next.Value - next.Span);
                var distance = 1d / next.Value;
                var error = next.Error * distance * distance;
                var span = Math.Abs(last - value);
                isFinal = Math.Max(error, span / 4d) > distance / 10d; // A closer shift is not possible.
                estimate = new(value, error, span);
            }
            if (rest.Count > 0)
            {
                found.AddRange(rest);
                return found;
            }
            pairs = Solve(plain, [], count, reverse, tol, rnd, int.MaxValue, out _, out isComplete, out _);
            return AddRepeated(plain, pairs, count, reverse, tol, rnd, isComplete);
        }

        // A single run finds only one copy of a repeated eigenvalue, so search what is left.
        private static List<EigenPair> AddRepeated(HpOperator op, List<EigenPair> pairs, int count, bool reverse, double tol, Random rnd, bool isComplete)
        {
            var n = pairs[0].Vector.Length;
            while (!(isComplete && pairs.Count == count) && pairs.Count < n)
            {
                var missing = count - pairs.Count;
                var next = Solve(op, pairs, Math.Max(missing, 1), reverse, tol, rnd, int.MaxValue, out _, out isComplete, out _);
                if (missing <= 0)
                {
                    var last = pairs[^1].Value;
                    var gain = reverse ? next[0].Value - last : last - next[0].Value;
                    if (gain <= tol * Math.Abs(last))
                        break;
                }
                pairs.AddRange(next);
                pairs.Sort((a, b) => reverse ? b.Value.CompareTo(a.Value) : a.Value.CompareTo(b.Value));
                if (pairs.Count > count)
                    pairs.RemoveRange(count, pairs.Count - count);
            }
            return pairs;
        }

        // Finds the extreme eigenpairs in the subspace orthogonal to the locked ones.
        private static List<EigenPair> Solve(HpOperator op, List<EigenPair> locked, int count, bool reverse, double tol, Random rnd, int maxSteps,
            out Status status, out bool isComplete, out Estimate estimate)
        {
            var n = op.Size;
            var size = n - locked.Count;
            var alpha = new List<double>();
            var beta = new List<double>();
            var V = new List<double[]>();
            var v = CreateRandomNormalizedVector(n, rnd);
            Orthogonalize(v, locked, V);
            Vectorized.Scale(v, 1d / Vectorized.Norm(v));
            var norm = 0d;
            var nextCheck = count + 10;
            while (true)
            {
                V.Add(v);
                var w = new double[n];
                op.Apply(v, w);
                var a = Vectorized.DotProduct(w, v, 0, n);
                alpha.Add(a);
                Orthogonalize(w, locked, V);
                var b = Vectorized.Norm(w);
                var m = V.Count;
                norm = Math.Max(norm, Math.Abs(a) + b);
                var isLast = m == size || b <= BreakdownTol * norm;
                if (isLast || m >= nextCheck || m >= maxSteps)
                {
                    status = CheckConvergence(op, alpha, beta, b, Math.Min(count, m), reverse, tol, ResidualFloor * norm, out estimate);
                    if (isLast && status == Status.Running)
                        status = Status.Stalled;

                    if (status != Status.Running)
                        break;

                    isComplete = false;
                    if (m >= maxSteps)
                        return [];

                    nextCheck = Math.Min(maxSteps, m + Math.Max(5, m / 8));
                }
                beta.Add(b);
                Vectorized.Scale(w, 1d / b);
                v = w;
            }
            isComplete = V.Count == size;
            return GetRitzPairs(alpha, beta, V, Math.Min(count, V.Count), reverse);
        }

        private static void Orthogonalize(Span<double> w, List<EigenPair> locked, List<double[]> V)
        {
            // The second pass restores the orthogonality lost by cancellation.
            for (int pass = 0; pass < 2; ++pass)
            {
                foreach (var pair in locked)
                    Vectorized.MultiplyAdd(pair.Vector, -Vectorized.DotProduct(w, pair.Vector, 0, w.Length), w);

                for (int i = V.Count - 1; i >= 0; --i)
                    Vectorized.MultiplyAdd(V[i], -Vectorized.DotProduct(w, V[i], 0, w.Length), w);
            }
        }

        // The residual |βₘ·qₘᵢ| bounds the error of the i-th eigenvalue.
        private static Status CheckConvergence(HpOperator op, List<double> alpha, List<double> beta, double b, int count, bool reverse, double tol, double floor, out Estimate estimate)
        {
            var m = alpha.Count;
            var q = new double[m];
            q[^1] = 1d;
            var indexes = SolveTridiagonal(alpha, beta, [q], false, reverse, out var d);
            var first = d[indexes[0]];
            var span = Math.Abs(d[indexes[Math.Min(count, m - 1)]] - first);
            estimate = new(first, Math.Abs(b * q[indexes[0]]), span);
            var status = Status.Converged;
            for (int i = 0; i < count; ++i)
            {
                var error = Math.Abs(b * q[indexes[i]]);
                var tolerance = op.GetTolerance(d[indexes[i]], span, tol);
                if (error <= tolerance && tolerance >= floor)
                    continue;

                if (error > Math.Max(tolerance, floor))
                    return Status.Running;

                status = Status.Stalled;
            }
            return status;
        }

        private static List<EigenPair> GetRitzPairs(List<double> alpha, List<double> beta, List<double[]> V, int count, bool reverse)
        {
            var m = V.Count;
            var Q = new double[m][];
            for (int i = 0; i < m; ++i)
            {
                Q[i] = new double[m];
                Q[i][i] = 1d;
            }
            var indexes = SolveTridiagonal(alpha, beta, Q, true, reverse, out var d);
            var pairs = new List<EigenPair>(count);
            for (int i = 0; i < count; ++i)
            {
                var index = indexes[i];
                var v = new double[V[0].Length];
                for (int j = 0; j < m; ++j)
                    Vectorized.MultiplyAdd(V[j], Q[index][j], v);

                Vectorized.Scale(v, 1d / Vectorized.Norm(v));
                pairs.Add(new(d[index], v));
            }
            return pairs;
        }

        private static int[] SolveTridiagonal(List<double> alpha, List<double> beta, double[][] Q, bool byRows, bool reverse, out double[] d)
        {
            var m = alpha.Count;
            var eigvals = alpha.ToArray();
            var e = new double[m];
            beta.CopyTo(0, e, 1, m - 1);
            ImplicitQL(eigvals, e, Q, true, byRows);
            var indexes = new int[m];
            for (int i = 0; i < m; ++i)
                indexes[i] = i;

            Array.Sort(indexes, (a, b) => reverse ? eigvals[b].CompareTo(eigvals[a]) : eigvals[a].CompareTo(eigvals[b]));
            d = eigvals;
            return indexes;
        }

        private static double[] CreateRandomNormalizedVector(int n, Random rnd)
        {
            var v = new double[n];
            for (int i = 0; i < n; ++i)
                v[i] = rnd.NextDouble() - 0.5;

            var norm = Vectorized.Norm(v);
            for (int i = 0; i < n; ++i)
                v[i] /= norm;

            return v;
        }


        /*
        Householder reduction of a real, symmetric matrix. On output, the orthogonal matrix Q
        is returned effecting the transformation. d returns the diagonal elements of the tridiagonal
        matrix, and e[0..n] the off-diagonal elements, with e[0] = 0.

        The algorithm was adapted from:
        Numerical Recipes 3rd Edition: The Art of Scientific Computing (3rd. ed.).
        William H. Press, Saul A. Teukolsky, William T. Vetterling, and Brian P. Flannery. 2007.
        Cambridge University Press, USA.
        */

        internal static double[][] Tridiagonalize(double[][] A, out double[] d, out double[] e, bool eigenvecs)
        {
            var n1 = A.Length;
            var n = n1 - 1;
            d = new double[n1];
            e = new double[n1];
            var Q = new double[n1][];
            var min = new int[n1];

            for (int i = 0; i <= n; ++i)
                Q[i] = new double[n1];

            for (int i = 0; i <= n; ++i)
            {
                var row = A[i];
                var m = row.Length - 1;
                for (int j = m; j >= 0; --j)
                {
                    var k = i + j;
                    if (i < min[k]) min[k] = i;
                    Q[k][i] = row[j];
                }
            }
            for (int i = n; i > 0; --i)
            {
                var Q_i = Q[i];
                var l = i - 1;
                var h = 0d;
                var m = min[i];
                if (l > 0)
                {
                    var scale = Vectorized.SumAbs(Q_i, m, i);
                    if (scale == 0d)            // Skip transformation.
                        e[i] = Q_i[l];
                    else
                    {
                        h = Vectorized.NormalizeAndSumSq(Q_i, m, i, scale);
                        var f = Q_i[l];
                        var g = f >= 0d ? -Math.Sqrt(h) : Math.Sqrt(h);
                        e[i] = scale * g;
                        h -= f * g;           // Now h is equation(11.2.4).
                        Q_i[l] = f - g;      // Store u in the ith row of Q.
                        for (int j = m; j <= l; ++j)
                        {
                            var Q_j = Q[j];
                            /* Next statement can be omitted if eigenvectors not wanted */
                            if (eigenvecs)
                                Q_j[i] = Q_i[j] / h; // Store u/H in ith column of Q.

                            g = Vectorized.DotProduct(Q_i, Q_j, 0, j + 1); // Form an element of Q · u in g.
                            for (int k = j + 1; k <= l; ++k)
                                g += Q[k][j] * Q_i[k];

                            e[j] = g / h;          // Form element of p in temporarily unused element of e.
                            if (j == m)
                                f = e[j] * Q_i[j];
                            else
                                f += e[j] * Q_i[j];
                        }
                        var hh = f / (h + h);      // Form K, equation (11.2.11).
                        for (int j = m; j <= l; ++j)
                        {
                            // Form q and store in e overwriting p.
                            f = Q_i[j];
                            e[j] = g = e[j] - hh * f;
                            var Q_j = Q[j];
                            for (int k = m; k <= j; ++k) // Reduce Q, equation (11.2.13).
                                Q_j[k] -= (f * e[k] + g * Q_i[k]);
                        }
                    }
                }
                else
                    e[i] = Q_i[l];

                d[i] = h;
            }
            /* Next statement can be omitted if eigenvectors not wanted */
            if (eigenvecs)
                d[0] = 0d;

            e[0] = 0d;
            /* Contents of this loop can be omitted if eigenvectors not
            wanted except for statement d[i] = Q[i,i]; */
            if (eigenvecs)
                for (int i = 0; i <= n; ++i) // Begin accumulation of transformation matrices.
                {
                    var Q_i = Q[i];
                    var l = i - 1;
                    var m = min[i];
                    if (d[i] != 0d)
                    {
                        // This block skipped when i = 0.
                        for (int j = m; j <= l; ++j)
                        {
                            var g = Q_i[m] * Q[m][j];
                            for (int k = m + 1; k <= l; ++k) // Use u and u/H stored in a to form P·Q.
                                g += Q_i[k] * Q[k][j];

                            for (int k = 0; k <= l; ++k)
                                Q[k][j] -= g * Q[k][i];
                        }
                    }
                    d[i] = Q_i[i]; // This statement remains.
                    Q_i[i] = 1d; // Reset row and column of a to identity matrix for next iteration.
                    for (int j = 0; j <= l; ++j)
                        Q[j][i] = Q_i[j] = 0d;
                }
            else
                for (int i = 0; i <= n; ++i) // Begin accumulation of transformation matrices.
                    d[i] = Q[i][i];          // This statement remains.

            return Q;

        }

        /*
        QL algorithm with implicit shifts, to determine the eigenvalues and eigenvectors of a
        real, symmetric, tridiagonal matrix, or of a real, symmetric matrix previously reduced
        by Tridiagonalize. On input, d[0..n] contains the diagonal elements of the tridiagonal matrix.
        On output, it returns the eigenvalues. The vector e[0..n] inputs the subdiagonal elements
        of the tridiagonal matrix, with e[0] arbitrary. On output e is destroyed. When finding only
        the eigenvalues, several lines may be omitted, as noted in the comments.
        If the eigenvectors of a tridiagonal matrix are desired, the matrix Q[0..n][0..n] is input
        as the identity matrix. If the eigenvectors of the matrix that has been reduced by Tridiagonalize
        are required, then Q is input as the matrix output by Tridiagonalize. In either case, the kth column
        of Q returns the normalized eigenvector corresponding to d[k].

        The algorithm was adapted from:
        Numerical Recipes 3rd Edition: The Art of Scientific Computing (3rd. ed.).
        William H. Press, Saul A. Teukolsky, William T. Vetterling, and Brian P. Flannery. 2007.
        Cambridge University Press, USA.
        */
        internal static void ImplicitQL(double[] d, double[] e, double[][] Q, bool eigenvecs, bool byRows = false)
        {
            var n = d.Length - 1;
            // It is convenient to renumber the elements of e.
            for (int i = 0; i < n; ++i)
                e[i] = e[i + 1];

            e[n] = 0d;
            for (int l = 0; l <= n; ++l)
            {
                var iter = 0;
                int m;
                do
                {
                    m = l;
                    while (m < n) // Look for a single small subdiagonal element to split the matrix.
                    {
                        var dd = Math.Abs(d[m]) + Math.Abs(d[m + 1]);
                        if (Math.Abs(e[m]) <= 1e-15 * dd)
                            break;
                        ++m;
                    }
                    if (m != l)
                    {
                        if (++iter == 30)
                            throw Exceptions.QLAlgorithmFailed();

                        var l1 = l + 1;
                        var g = (d[l1] - d[l]) / (e[l] * 2d); // Form shift.
                        var r = HpLinearSolver.Hypot(g, 1d);
                        g = d[m] - d[l] + e[l] / (g + Math.CopySign(r, g)); // This is dm − ks.
                        var s = 1d;
                        var c = s;
                        var p = 0d;
                        var i = m - 1;
                        while (i >= l)     // A plane rotation as in the original QL,
                        {                  // followed by Givens rotations to restore tridiagonal form
                            var i1 = i + 1;
                            var f = s * e[i];
                            var b = c * e[i];
                            r = HpLinearSolver.Hypot(f, g);
                            e[i1] = r;
                            if (r == 0d) // Recover from underflow.
                            {
                                d[i1] -= p;
                                e[m] = 0d;
                                break;
                            }
                            s = f / r;
                            c = g / r;
                            if (p == 0d)
                                g = d[i1];
                            else
                                g = d[i1] - p;

                            r = (d[i] - g) * s + c * b * 2d;
                            p = s * r;
                            d[i1] = g + p;
                            g = c * r - b;

                            // Next loop can be omitted if eigenvectors not wanted
                            if (byRows)
                                Vectorized.Rotate(Q[i], Q[i1], c, s);
                            else if (eigenvecs)
                                for (int k = 0; k < Q.Length; ++k)     // Form eigenvectors.
                                {
                                    var Q_k = Q[k];
                                    f = Q_k[i1];
                                    Q_k[i1] = s * Q_k[i] + c * f;
                                    Q_k[i] = c * Q_k[i] - s * f;
                                }

                            --i;
                        }
                        if (r == 0d && i >= l)
                            continue;

                        d[l] -= p;
                        e[l] = g;
                        e[m] = 0d;
                    }
                } while (m != l);
            }
        }
    }
}

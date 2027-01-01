using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Calcpad.Core
{
    internal abstract class HpOperator(int size)
    {
        internal int Size { get; } = size;
        internal abstract void Apply(double[] x, double[] y);
        internal abstract double GetTolerance(double value, double span, double tol);
    }

    internal sealed class PlainOperator(double[][] A) : HpOperator(A.Length)
    {
        internal override void Apply(double[] x, double[] y)
        {
            Array.Clear(y, 0, y.Length);
            for (int i = 0; i < Size; ++i)
            {
                var A_i = A[i];
                var len = A_i.Length;
                if (len == 0) // Empty rows are not stored.
                    continue;

                y[i] += Vectorized.DotProduct(A_i, x.AsSpan(i), 0, len);
                Vectorized.MultiplyAdd(A_i.AsSpan(1), x[i], y.AsSpan(i + 1)); // Symmetric contribution
            }
        }

        // The span is included, so that adding a constant to the diagonal does not reduce the accuracy.
        internal override double GetTolerance(double value, double span, double tol) => tol * Math.Min(Math.Abs(value), span);
    }

    // Multiplies by (A - σI)⁻¹ for the lowest eigenvalues, or by (σI - A)⁻¹ for the largest.
    internal sealed class HpShiftInvert : HpOperator
    {
        private const double PivotTol = 1e-14;
        private const int BlockSize = 32;
        private const int ParallelThreshold = 128;
        private readonly double[][] _U; // LDLT factorization, D is on the diagonal.
        private readonly double _sign;
        private readonly double _shift;

        private HpShiftInvert(double[][] U, double sign, double shift) : base(U.Length)
        {
            _U = U;
            _sign = sign;
            _shift = shift;
        }

        internal double Shift => _shift;

        internal double GetEigenvalue(double value) => _shift + _sign / value;

        // Relative to both the eigenvalue and its distance to the shift.
        internal override double GetTolerance(double value, double span, double tol) =>
            tol * Math.Abs(value) * Math.Min(1d, Math.Abs(GetEigenvalue(value) * value));

        // Counts the leading eigenvalues that are not lost in the rounding of a much larger shift.
        internal int CountAccurate(List<HpEigenSolver.EigenPair> pairs, double tol)
        {
            for (int i = 1; i < pairs.Count; ++i)
            {
                var value = pairs[i].Value;
                var distance = Math.Abs(value - _shift);
                var rounding = 1e-15 * distance;
                if (rounding > tol * Math.Abs(value) &&
                    rounding < Math.Abs(value) && // Otherwise, it is zero.
                    Math.Abs(value - pairs[i - 1].Value) > 0.1 * distance)
                    return i;
            }
            return pairs.Count;
        }

        // Gets the end of each row after factorization, and the cost of factorization relative to multiplication.
        internal static int[] GetReach(double[][] A, out int ratio)
        {
            var n = A.Length;
            var reach = new int[n];
            double work = 0d, size = 0d;
            for (int i = 0; i < n; ++i)
            {
                reach[i] = Math.Max(i + Math.Max(A[i].Length, 1), i > 0 ? reach[i - 1] : 0);
                double len = reach[i] - i;
                work += len * len;
                size += A[i].Length;
            }
            ratio = (int)Math.Min(work / Math.Max(size, n), n);
            return reach;
        }

        // Places the shift just outside the spectrum. The factorization succeeds only if there are no eigenvalues beyond it, except the skipped ones.
        internal static HpShiftInvert Create(double[][] A, int[] reach, double sign, double value, double error, double span, int skipped)
        {
            if (skipped == 0 && sign * value > 0d && Math.Abs(value) <= 100d * span)
            {
                var U = Factorize(A, reach, sign, 0d, 0);
                if (U is not null)
                    return new(U, sign, 0d);
            }
            var distance = Math.Max(Math.Max(error, span / 4d), 1e-13 * Math.Abs(value));
            if (distance == 0d)
                distance = 1e-13;

            for (int i = 0; i < 40; ++i)
            {
                var shift = value - sign * distance;
                var U = Factorize(A, reach, sign, shift, skipped);
                if (U is not null)
                    return new(U, sign, shift);

                distance *= 8d;
            }
            return null;
        }

        private static double[][] Factorize(double[][] A, int[] reach, double sign, double shift, int skipped)
        {
            var n = A.Length;
            var negative = 0;
            var U = new double[n][];
            var limits = new double[n];
            for (int i = 0; i < n; ++i)
            {
                var row = new double[reach[i] - i];
                A[i].CopyTo(row, 0);
                row[0] -= shift;
                if (sign < 0d)
                    Vectorized.Scale(row, -1d);

                limits[i] = PivotTol * Math.Abs(row[0]);
                U[i] = row;
            }
            for (int start = 0; start < n; start += BlockSize)
            {
                var end = Math.Min(start + BlockSize, n);
                for (int i = start; i < end; ++i)
                {
                    Eliminate(U, start, i, i);
                    // The number of negative pivots is equal to the number of eigenvalues beyond the shift.
                    var pivot = U[i][0];
                    if (!(Math.Abs(pivot) > limits[i]) || pivot < 0d && ++negative > skipped)
                        return null;
                }
                var last = reach[end - 1];
                if (last - end > ParallelThreshold)
                    Parallel.For(end, last, i => Eliminate(U, start, end, i));
                else
                    for (int i = end; i < last; ++i)
                        Eliminate(U, start, end, i);
            }
            return negative == skipped ? U : null;
        }

        // Subtracts rows from start to end from the i-th row.
        private static void Eliminate(double[][] U, int start, int end, int i)
        {
            var U_i = U[i];
            for (int k = start; k < end; ++k)
            {
                var U_k = U[k];
                var j = i - k;
                if (j < U_k.Length && U_k[j] != 0d)
                    Vectorized.MultiplyAdd(U_k.AsSpan(j), -U_k[j] / U_k[0], U_i);
            }
        }

        internal override void Apply(double[] x, double[] y)
        {
            x.CopyTo(y, 0);
            for (int i = 0; i < Size; ++i)
            {
                var U_i = _U[i];
                y[i] /= U_i[0];
                Vectorized.MultiplyAdd(U_i.AsSpan(1), -y[i], y.AsSpan(i + 1));
            }
            for (int i = Size - 1; i >= 0; --i)
            {
                var U_i = _U[i];
                var len = U_i.Length - 1;
                if (len > 0)
                    y[i] -= Vectorized.DotProduct(U_i.AsSpan(1), y.AsSpan(i + 1), 0, len) / U_i[0];
            }
        }
    }
}

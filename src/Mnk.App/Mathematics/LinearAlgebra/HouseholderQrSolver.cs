using Mnk.App.Models;

namespace Mnk.App.Mathematics.LinearAlgebra;

public static class HouseholderQrSolver
{
    private const double MachineEpsilon = 2.220446049250313e-16;
    private const int RhsExponentLimit = 450;

    /// <summary>Solves a full-column-rank least-squares problem without modifying the inputs.</summary>
    /// <remarks>On failure, coefficients is empty. On success, coefficients follow the original column order.</remarks>
    public static FitStatus Solve(double[,]? matrix, double[]? rightHandSide, out double[] coefficients)
    {
        coefficients = Array.Empty<double>();
        if (matrix is null || rightHandSide is null)
        {
            return FitStatus.InvalidData;
        }

        int rowCount = matrix.GetLength(0);
        int columnCount = matrix.GetLength(1);
        if (columnCount == 0 || rowCount < columnCount || rightHandSide.Length != rowCount ||
            matrix.GetLowerBound(0) != 0 || matrix.GetLowerBound(1) != 0)
        {
            return FitStatus.InvalidData;
        }

        double matrixMax = 0;
        double rhsMax = 0;
        for (int row = 0; row < rowCount; row++)
        {
            double rhsValue = rightHandSide[row];
            if (!double.IsFinite(rhsValue))
            {
                return FitStatus.InvalidData;
            }

            rhsMax = Math.Max(rhsMax, Math.Abs(rhsValue));
            for (int column = 0; column < columnCount; column++)
            {
                double value = matrix[row, column];
                if (!double.IsFinite(value))
                {
                    return FitStatus.InvalidData;
                }

                matrixMax = Math.Max(matrixMax, Math.Abs(value));
            }
        }

        if (matrixMax == 0)
        {
            return FitStatus.RankDeficient;
        }

        int matrixExponent = Math.ILogB(matrixMax);
        // Leave the RHS in its original scale when its magnitude permits it.
        int rhsExponent = rhsMax == 0 ? 0 : Math.ILogB(rhsMax);
        rhsExponent -= Math.Clamp(rhsExponent, -RhsExponentLimit, RhsExponentLimit);

        var r = new double[rowCount, columnCount];
        var transformedRhs = new double[rowCount];
        bool rhsScaleLostValue = false;
        for (int row = 0; row < rowCount; row++)
        {
            transformedRhs[row] = Math.ScaleB(rightHandSide[row], -rhsExponent);
            rhsScaleLostValue |= rightHandSide[row] != 0 && transformedRhs[row] == 0;
            for (int column = 0; column < columnCount; column++)
            {
                r[row, column] = Math.ScaleB(matrix[row, column], -matrixExponent);
            }
        }

        int[] columnOrder = Enumerable.Range(0, columnCount).ToArray();
        double rankThreshold = 0;
        for (int step = 0; step < columnCount; step++)
        {
            int pivotColumn = step;
            double pivotNorm = ColumnNorm(r, step, step);
            for (int column = step + 1; column < columnCount; column++)
            {
                double norm = ColumnNorm(r, step, column);
                if (norm > pivotNorm)
                {
                    pivotColumn = column;
                    pivotNorm = norm;
                }
            }

            if (step == 0)
            {
                rankThreshold = Math.Max(rowCount, columnCount) * MachineEpsilon * pivotNorm;
            }

            if (pivotNorm <= rankThreshold)
            {
                return FitStatus.RankDeficient;
            }

            if (pivotColumn != step)
            {
                for (int row = 0; row < rowCount; row++)
                {
                    (r[row, step], r[row, pivotColumn]) = (r[row, pivotColumn], r[row, step]);
                }

                (columnOrder[step], columnOrder[pivotColumn]) = (columnOrder[pivotColumn], columnOrder[step]);
            }

            ApplyReflection(r, transformedRhs, step, pivotNorm);
        }

        if (rhsScaleLostValue)
        {
            return FitStatus.NumericalLimit;
        }

        var pivotedSolution = new double[columnCount];
        var solution = new double[columnCount];
        for (int row = columnCount - 1; row >= 0; row--)
        {
            double value = transformedRhs[row];
            for (int column = row + 1; column < columnCount; column++)
            {
                value = Math.FusedMultiplyAdd(-r[row, column], pivotedSolution[column], value);
            }

            pivotedSolution[row] = value / r[row, row];
            double coefficient = Math.ScaleB(pivotedSolution[row], rhsExponent - matrixExponent);
            if (!double.IsFinite(coefficient))
            {
                return FitStatus.NumericalLimit;
            }

            solution[columnOrder[row]] = coefficient;
        }

        coefficients = solution;
        return FitStatus.Success;
    }

    private static double ColumnNorm(double[,] matrix, int firstRow, int column)
    {
        int rowCount = matrix.GetLength(0);
        double scale = 0;
        for (int row = firstRow; row < rowCount; row++)
        {
            scale = Math.Max(scale, Math.Abs(matrix[row, column]));
        }

        if (scale == 0)
        {
            return 0;
        }

        double scaledSum = 0;
        for (int row = firstRow; row < rowCount; row++)
        {
            double scaled = matrix[row, column] / scale;
            scaledSum = Math.FusedMultiplyAdd(scaled, scaled, scaledSum);
        }

        return scale * Math.Sqrt(scaledSum);
    }

    private static void ApplyReflection(double[,] r, double[] rightHandSide, int step, double norm)
    {
        int rowCount = r.GetLength(0);
        int columnCount = r.GetLength(1);
        double first = r[step, step];
        double diagonal = -Math.CopySign(norm, first);
        double leadingDifference = first - diagonal;
        double tau = 1 - first / diagonal;

        // The reflector is H = I - tau*v*v^T. Its leading entry is implicitly one.
        // Store the tail of v below the diagonal, where back substitution will not read it.
        r[step, step] = diagonal;
        for (int row = step + 1; row < rowCount; row++)
        {
            r[row, step] /= leadingDifference;
        }

        for (int column = step + 1; column < columnCount; column++)
        {
            double projection = r[step, column];
            for (int row = step + 1; row < rowCount; row++)
            {
                projection = Math.FusedMultiplyAdd(r[row, step], r[row, column], projection);
            }

            projection *= tau;
            r[step, column] -= projection;
            for (int row = step + 1; row < rowCount; row++)
            {
                r[row, column] = Math.FusedMultiplyAdd(-r[row, step], projection, r[row, column]);
            }
        }

        double rhsProjection = rightHandSide[step];
        for (int row = step + 1; row < rowCount; row++)
        {
            rhsProjection = Math.FusedMultiplyAdd(r[row, step], rightHandSide[row], rhsProjection);
        }

        rhsProjection *= tau;
        rightHandSide[step] -= rhsProjection;
        for (int row = step + 1; row < rowCount; row++)
        {
            rightHandSide[row] = Math.FusedMultiplyAdd(-r[row, step], rhsProjection, rightHandSide[row]);
        }
    }
}

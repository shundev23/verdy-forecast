using VerdyForecast.Domain.Forecasting;

namespace VerdyForecast.Domain.Tests.Forecasting;

// 期待値は手計算（代入して確かめられる）
public class LinearSolverTests
{
    [Fact]
    public void Solve_ThreeByThree_ReturnsSolution()
    {
        // 2x + y − z = 8、−3x − y + 2z = −11、−2x + y + 2z = −3 の解は x = 2、y = 3、z = −1
        double[][] matrix = [[2, 1, -1], [-3, -1, 2], [-2, 1, 2]];

        var solution = LinearSolver.Solve(matrix, [8, -11, -3]);

        solution.ShouldNotBeNull();
        solution[0].ShouldBe(2, 1e-12);
        solution[1].ShouldBe(3, 1e-12);
        solution[2].ShouldBe(-1, 1e-12);
    }

    [Fact]
    public void Solve_ZeroOnDiagonal_SwapsRowsAndReturnsSolution()
    {
        // 左上が 0 なので、行を入れ替えないと解けない。y = 2、x = 3
        double[][] matrix = [[0, 1], [1, 0]];

        var solution = LinearSolver.Solve(matrix, [2, 3]);

        solution.ShouldNotBeNull();
        solution[0].ShouldBe(3, 1e-12);
        solution[1].ShouldBe(2, 1e-12);
    }

    [Fact]
    public void Solve_TiedPivotCandidates_UsesUpperRow()
    {
        // 1列目は1行目と3行目が同じ大きさ（1）。上の1行目をピボットにすると、ピボットは 1、0.75、−1.2e-10 で、
        // どれも境目（いちばん大きい値 1 の 1e-10 倍）を超えるので解ける。
        // 下の3行目を選ぶと、最後のピボットが 0.9e-10 になって、解けない（null）と判定してしまう
        double[][] matrix = [[1, 0.5, 0], [0.5, 1, 0], [1, 0, -1.2e-10]];

        var solution = LinearSolver.Solve(matrix, [1.5, 1.5, 1]);

        solution.ShouldNotBeNull();
        solution[0].ShouldBe(1, 1e-12);
        solution[1].ShouldBe(1, 1e-12);
        solution[2].ShouldBe(0, 1e-12);
    }

    [Fact]
    public void Solve_AllZeroMatrix_ReturnsNull()
    {
        double[][] matrix = [[0, 0], [0, 0]];

        LinearSolver.Solve(matrix, [1, 1]).ShouldBeNull();
    }

    [Fact]
    public void Solve_NaNPivot_ReturnsNull()
    {
        // NaN との比較は false になるので、判定の書き方を誤ると、NaN の解を返してしまう
        double[][] matrix = [[double.NaN, 0], [0, 1]];

        LinearSolver.Solve(matrix, [0, 0]).ShouldBeNull();
    }

    [Fact]
    public void Solve_HessianShapeWithNaN_ReturnsNull()
    {
        // 係数の推定の途中が NaN になったときのヘッセ行列の形（決まった位置だけ 0）。
        // いちばん大きい値を出すときに NaN は飛ばされるので、いちばん大きい値は 0 になる
        double[][] matrix = [[double.NaN, 0, double.NaN], [0, double.NaN, double.NaN], [double.NaN, double.NaN, double.NaN]];

        LinearSolver.Solve(matrix, [0, 0, 0]).ShouldBeNull();
    }

    [Fact]
    public void Solve_SingularMatrix_ReturnsNull()
    {
        // 2行目が1行目の2倍なので、解が1つに決まらない
        double[][] matrix = [[1, 2], [2, 4]];

        LinearSolver.Solve(matrix, [3, 6]).ShouldBeNull();
    }

    // ピボットの絶対値が、行列のいちばん大きい値（絶対値）の 1e-10 倍以下なら、解けないとみなす。
    // 境目の値はテストとコードで同じ計算（1e-10 × scale）なので、ちょうど等しくなる。
    // 1024 は、判定が行列の大きさに比例する（相対的な）ことを確かめるため（決まった 1e-10 で比べると、1.024e-7 は解けてしまう）
    [Theory]
    [InlineData(1.0)]
    [InlineData(1024.0)]
    public void Solve_PivotAtRelativeTolerance_ReturnsNull(double scale)
    {
        double[][] matrix = [[scale, 0], [0, 1e-10 * scale]];

        LinearSolver.Solve(matrix, [1, 1]).ShouldBeNull();
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1024.0)]
    public void Solve_PivotAboveRelativeTolerance_ReturnsSolution(double scale)
    {
        double[][] matrix = [[scale, 0], [0, 2e-10 * scale]];

        var solution = LinearSolver.Solve(matrix, [scale, 2e-10 * scale]);

        solution.ShouldNotBeNull();
        solution[0].ShouldBe(1, 1e-12);
        solution[1].ShouldBe(1, 1e-12);
    }

    [Fact]
    public void Solve_DoesNotChangeInputs()
    {
        // 行の入れ替えと、0 でない係数での消去の両方が起きる行列（行をコピーしていないと、中身が書き換わる）
        double[][] matrix = [[1, 2], [3, 4]];
        double[] rightHandSide = [5, 6];

        LinearSolver.Solve(matrix, rightHandSide);

        matrix[0].ShouldBe([1.0, 2.0]);
        matrix[1].ShouldBe([3.0, 4.0]);
        rightHandSide.ShouldBe([5.0, 6.0]);
    }
}

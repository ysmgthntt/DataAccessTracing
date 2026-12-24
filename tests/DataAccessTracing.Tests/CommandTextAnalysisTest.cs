using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public class CommandTextAnalysisTest
    {
#if !NET35
        [Fact]
        public void SameInstanceIsAnalyzedOnce()
        {
            string commandText = "SELECT A FROM T WHERE Id = 1 AND 1 = 1 AND N = '@name'";
            var analysis = CommandTextAnalysis.Get(commandText);

            Assert.Same(analysis, CommandTextAnalysis.Get(commandText));
            Assert.Same(analysis.Shape, analysis.Shape);
            Assert.Same(analysis.GetValidationResult(ParameterBindingMode.Named).Issues, analysis.GetValidationResult(ParameterBindingMode.Named).Issues);
            Assert.Equal(new[] { "@name" }, analysis.GetValidationResult(ParameterBindingMode.Named).NamesOnlyInStringLiterals);
            Assert.Same(analysis.GetValidationResult(ParameterBindingMode.Named).NamesOnlyInStringLiterals, analysis.GetValidationResult(ParameterBindingMode.Named).NamesOnlyInStringLiterals);
        }

        [Fact]
        public void AnalysisIsReleasedWithCommandText()
        {
            // 結果はコマンドテキストを参照しているが、それによってキャッシュに残り続けることはない。
            WeakReference[] references = Analyze();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            foreach (var reference in references)
                Assert.False(reference.IsAlive);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference[] Analyze()
            {
                string commandText = string.Concat("SELECT A FROM T WHERE 1 = 1 AND Id = ", Guid.NewGuid().ToString("N"));
                var analysis = CommandTextAnalysis.Get(commandText);
                Assert.NotEmpty(analysis.Shape.Literals);
                Assert.NotEmpty(analysis.GetValidationResult(ParameterBindingMode.Named).Issues);
                return [new WeakReference(commandText), new WeakReference(analysis)];
            }
        }
#else
        // net35 には ConditionalWeakTable がなく、キャッシュしない。
        [Fact]
        public void SameInstanceIsAnalyzedOnce() { }

        [Fact]
        public void AnalysisIsReleasedWithCommandText() { }
#endif

        [Fact]
        public void DifferentInstancesWithSameContentAreAnalyzedSeparately()
        {
            // 内容で比べると、コマンドテキスト全体のハッシュの計算が必要になり、結果をコマンドテキストと一緒に回収することもできなくなるため、参照で比べる。
            string commandText = "SELECT A FROM T WHERE Id = 1";
            string copy = new(commandText.ToCharArray());
            Assert.Equal(commandText, copy);
            Assert.NotSame(commandText, copy);

            Assert.NotSame(CommandTextAnalysis.Get(commandText), CommandTextAnalysis.Get(copy));
        }

        [Fact]
        public void IssuesDependOnParameterBindingMode()
        {
            // OraclePositional では、同じ名前のプレースホルダーにも別々の値が割り当てられるため、同じ値同士の比較にならない。
            var analysis = CommandTextAnalysis.Get("SELECT A FROM T WHERE :p = :p");

            Assert.Equal(new[] { CommandTextIssue.SelfComparison }, analysis.GetValidationResult(ParameterBindingMode.Named).Issues);
            Assert.Empty(analysis.GetValidationResult(ParameterBindingMode.OraclePositional).Issues);
            Assert.Equal(new[] { CommandTextIssue.SelfComparison }, analysis.GetValidationResult(ParameterBindingMode.Named).Issues);
        }

        [Fact]
        public void IssuesAreReturnedInValidationOrder()
        {
            string commandText = "UPDATE T SET A = 1 AND B = 2";

            // 抑止された理由の次の理由を通知できるよう、最初の 1 つだけでなくすべて持つ。
            Assert.Equal(
                new[] { CommandTextIssue.MissingWhereClause, CommandTextIssue.AndInSetClause },
                CommandTextAnalysis.Get(commandText).GetValidationResult(ParameterBindingMode.Named).Issues);
        }
    }
}

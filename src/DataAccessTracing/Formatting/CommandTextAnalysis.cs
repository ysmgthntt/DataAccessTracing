#if COMMAND_TEXT_VALIDATION || REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
#if !NET35
using System.Runtime.CompilerServices;
#endif
#if COMMAND_TEXT_VALIDATION
using DataAccessTracing.Diagnostics;
#endif

namespace DataAccessTracing.Formatting
{
    // コマンドテキストの解析結果 (書き方の誤りと形)。それぞれ、最初に使うときに解析する。
    // 複数の実行から同時に参照されることがあるが、どのスレッドで解析しても結果は同じため、ロックしない。
    internal sealed class CommandTextAnalysis
    {
#if !NET35
        // 同じコマンドテキストを実行のたびに解析し直さないよう、文字列のインスタンスごとに持つ (内容が同じでも、インスタンスが違えば解析し直す)。
        // 定数の SQL や、 Dapper と EF Core のパラメーター付きクエリでは、実行のたびに同じインスタンスが渡される。
        // 文字列が回収されると結果も回収されるため、毎回組み立てる SQL でも増え続けず、埋め込まれた値が文字列より長く残ることもない。
        private static readonly ConditionalWeakTable<string, CommandTextAnalysis> s_cache = new();
#endif

        private readonly string _commandText;

        private CommandTextAnalysis(string commandText) => _commandText = commandText;

        internal static CommandTextAnalysis Get(string commandText)
        {
#if !NET35
            return s_cache.GetValue(commandText, Create);
#else
            return Create(commandText);
#endif

            static CommandTextAnalysis Create(string commandText) => new(commandText);
        }

#if REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
        internal CommandShape Shape => field ??= CommandShape.Create(_commandText);
#endif

#if COMMAND_TEXT_VALIDATION
        // ParameterBindingMode によって結果が変わるため、最後に使ったモードの結果だけを持つ (1 つのアプリケーションでは、ふつう 1 つのモードだけを使う)。
        private ValidationResult? _validationResult;

        internal ValidationResult GetValidationResult(ParameterBindingMode bindingMode)
        {
            ValidationResult? result = _validationResult;
            if (result is null || result.BindingMode != bindingMode)
                _validationResult = result = new(_commandText, bindingMode);
            return result;
        }

        // モードと結果の組み合わせがほかのスレッドから食い違って見えないよう、 1 つの参照で差し替える。
        internal sealed class ValidationResult(string commandText, ParameterBindingMode bindingMode)
        {
            internal ParameterBindingMode BindingMode { get; } = bindingMode;

            // 書き方の誤りの理由を、 CommandTextValidator.Validate が返す順に並べたもの。
            internal CommandTextIssue[] Issues => field ??= CommandTextValidator.Validate(commandText, BindingMode).ToArray();

            // パラメーターを登録したコマンドでだけ使う。ほとんどのコマンドテキストでは空になる。
            internal string[] NamesOnlyInStringLiterals => field ??= CommandTextValidator.FindNamesOnlyInStringLiterals(commandText, BindingMode);
        }
#endif
    }
}
#endif

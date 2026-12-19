namespace DataAccessTracing.Internal
{
    // ビルドした DLL から、どの実験機能がコンパイルに含まれているかを確認するための定数。
    internal static class BuildFeatures
    {
#if COMMAND_TEXT_VALIDATION
        internal const bool CommandTextValidation = true;
#else
        internal const bool CommandTextValidation = false;
#endif

#if REPEATED_QUERY_DETECTION
        internal const bool RepeatedQueryDetection = true;
#else
        internal const bool RepeatedQueryDetection = false;
#endif

#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
        internal const bool LiteralInsteadOfParameterDetection = true;
#else
        internal const bool LiteralInsteadOfParameterDetection = false;
#endif
    }
}

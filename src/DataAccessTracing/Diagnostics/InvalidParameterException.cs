namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Represents an exception that occurs when invalid command parameters are detected.
    /// </summary>
    public sealed class InvalidParameterException : DataAccessTracingException
    {
        private readonly InvalidParameterDetails _details;

        /// <summary>
        /// Gets information about the command execution associated with the invalid parameters.
        /// </summary>
        public CommandExecutionInfo ExecutionInfo => _details.ExecutionInfo;

        /// <summary>
        /// Gets the parameters that were detected as invalid.
        /// </summary>
        public ParameterInfo[] InvalidParameters => _details.InvalidParameters;

        /// <summary>
        /// Gets the reason why the parameters were detected as invalid.
        /// </summary>
        public InvalidParameterReason Reason => _details.Reason;

        /// <summary>
        /// Initializes a new instance of the <see cref="InvalidParameterException"/> class.
        /// </summary>
        /// <param name="details">Details about the invalid parameters.</param>
        /// <remarks>
        /// The message contains the reason, the names of the invalid parameters and the <see cref="CommandExecutionInfo.CommandTextHash"/>.
        /// It does not contain the command text or parameter values, which may contain sensitive information.
        /// </remarks>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0290")]
        public InvalidParameterException(InvalidParameterDetails details)
            : base(CreateMessage(details))
        {
            _details = details;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0305")]
        internal static string CreateMessage(InvalidParameterDetails details)
        {
            // base のコンストラクターにメッセージを渡すため、null チェックもここで行う。
            // 例外のコンストラクターで例外を出すことになるが、 null を受け入れると Reason などの参照時に NullReferenceException となり
            // 原因が分かりにくくなるため、誤用はここで検出する。ライブラリ内では必ず null 以外を渡しており、null 以外では例外は発生しない。
            ArgumentNullException.ThrowIfNull(details);

            var names = details.InvalidParameters
                .Select(p => string.IsNullOrEmpty(p.ParameterName) ? "(unnamed)" : p.ParameterName);
            // 重複の場合は同じ名前のパラメーターが複数含まれるため、名前ごとに 1 回だけ出力する。
            // 同じ名前かどうかは、重複の検出と同じ比較方法 (Named では大文字と小文字を区別しない) で判定する。
            if (details.Reason == InvalidParameterReason.DuplicateParameterName)
                names = names.Distinct(details.ExecutionInfo.ParameterNameComparer);
            var joinedNames = string.Join(", ", names.ToArray());
            var message = details.Reason switch
            {
                InvalidParameterReason.DuplicateParameterName => $"Duplicate parameter names were detected: {joinedNames}",
                InvalidParameterReason.MissingInCommandText => $"Parameters are not referenced in the command text: {joinedNames}",
                _ => $"Invalid parameters were detected ({details.Reason}): {joinedNames}",
            };
            // ValidationSuppressedCommandTextHashes に指定するハッシュ。
            return $"{message} (CommandText hash: {details.ExecutionInfo.CommandTextHash})";
        }
    }
}

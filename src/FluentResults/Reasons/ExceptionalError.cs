using System.Runtime.CompilerServices;

namespace Reaparr.FluentResults
{
    /// <summary>
    /// Identifies the source file, member, and line where an exception crossed into a result.
    /// </summary>
    public sealed record CallerLocation(string File, string Member, int Line);

    /// <summary>
    /// Error class which stores additionally the exception
    /// </summary>
    public class ExceptionalError : Error, IExceptionalError
    {
        /// <summary>
        /// Exception of the error
        /// </summary>
        public Exception Exception { get; }

        private (string Path, string Member, int Line) _origin;
        private bool _fromTry;

        /// <summary>The exception-to-result boundary, separate from metadata exposed by the API.</summary>
        public CallerLocation Caller => new(Path.GetFileName(_origin.Path), _origin.Member, _origin.Line);

        internal void SetCaller(string memberName, string sourceFilePath, int sourceLineNumber, bool fromTry = false)
        {
            // A catch handler can construct or forward an error. Keep the innermost Try boundary.
            if (_fromTry)
                return;

            _origin = (sourceFilePath, memberName, sourceLineNumber);
            _fromTry = fromTry;
        }

        /// <summary>
        /// Initialize a new instance with an exception
        /// </summary>
        public ExceptionalError(
            Exception exception,
            [CallerMemberName] string memberName = "",
            [CallerFilePath] string sourceFilePath = "",
            [CallerLineNumber] int sourceLineNumber = 0
        )
            : this(exception.Message, exception, memberName, sourceFilePath, sourceLineNumber) { }

        /// <summary>
        /// Initialize a new instance with a custom message and an exception
        /// </summary>
        public ExceptionalError(
            string message,
            Exception exception,
            [CallerMemberName] string memberName = "",
            [CallerFilePath] string sourceFilePath = "",
            [CallerLineNumber] int sourceLineNumber = 0
        )
            : base(message)
        {
            Exception = exception;
            _origin = (sourceFilePath, memberName, sourceLineNumber);
        }

        /// <summary>
        /// ToString override
        /// </summary>
        public override string ToString()
        {
            return new ReasonStringBuilder()
                .WithReasonType(GetType())
                .WithInfo(nameof(Message), Message)
                .WithInfo(nameof(Metadata), string.Join("; ", Metadata))
                .WithInfo(nameof(Reasons), ReasonFormat.ErrorReasonsToString(Reasons))
                .WithInfo(nameof(Exception), Exception.ToString())
                .Build();
        }
    }
}

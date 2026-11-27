// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Web.Logging;

namespace VitalStream.Web.Hosting;

/// <summary>
/// The one line printed for an exception that ends the process. It follows the log rules: types and stack traces
/// only. The exception to that is the message of a refused setting, which this application writes itself. Other
/// messages can echo values, as the configuration binder's do.
/// </summary>
public static class CrashReport
{
    public const string Category = "VitalStream.Web.Hosting.CrashReport";

    private const string Template = "Unhandled exception; the process is stopping";

    public static string Format(object thrown)
    {
        List<KeyValuePair<string, object?>> state = [new("{OriginalFormat}", Template)];
        if (thrown is not Exception)
        {
            state.Add(new("ThrownType", thrown.GetType().FullName));
        }

        var failures = ValidationMessages(thrown);
        if (failures.Length > 0)
        {
            state.Add(new("ValidationFailures", failures));
        }

        return LogLineFormatter.Format(LogLevel.Critical, Category, new EventId(4), state, thrown as Exception);
    }

    private static string ValidationMessages(object thrown)
    {
        IEnumerable<object> candidates = thrown is AggregateException aggregate ? aggregate.InnerExceptions : [thrown];
        return string.Join(' ', candidates.OfType<OptionsValidationException>().Select(failure => failure.Message));
    }
}

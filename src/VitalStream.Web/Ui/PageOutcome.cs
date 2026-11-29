// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>What an endpoint handler answered when a page called it: its status and, for some, a value. Never prints it.</summary>
public sealed record PageOutcome(int Status, object? Value)
{
    public bool Succeeded => Status is >= 200 and < 300;

    /// <summary>
    /// True only when the step-up check itself refused, so that entering the passphrase helps. A 403 from the handler
    /// means something else.
    /// </summary>
    public bool StepUpRequired { get; init; }

    public static PageOutcome From(IResult result) => new(
        (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK,
        (result as IValueHttpResult)?.Value);

    public override string ToString() => nameof(PageOutcome);
}

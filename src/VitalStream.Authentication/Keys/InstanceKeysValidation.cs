// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Refuses to start without the instance keys or, unless allowed, without lockable memory. It runs with the other
/// settings checks at start, before any hosted service or request, and also switches core dumps off.
/// </summary>
public sealed class InstanceKeysValidation : IValidateOptions<InstanceKeyOptions>
{
    public ValidateOptionsResult Validate(string? name, InstanceKeyOptions options)
    {
        try
        {
            MemoryGuard.Apply(options.AllowUnlockedMemory);
            using var keys = InstanceKeys.Load(options.File);
            return DataProtectionSetup.CheckDirectory(options.DataProtectionDirectory)
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(DataProtectionSetup.DirectoryRefused);
        }
        catch (OptionsValidationException refused)
        {
            return ValidateOptionsResult.Fail(refused.Failures);
        }
    }
}

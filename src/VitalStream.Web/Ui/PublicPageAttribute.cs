// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>Marks a page a visitor without a session may see. Every other page needs one (see <see cref="PageAccessMiddleware"/>).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class PublicPageAttribute : Attribute;

// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Removes an implementation from direct registration, for example when a decorator provides it.</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    internal class CatalogExcludeAttribute<T> : Attribute
    {
    }
}

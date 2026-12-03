// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Documents.Word
{
    internal record WordTransformPaint(IReadOnlyList<WordPaint> Children, Matrix3x2 Transform) : WordPaint;
}

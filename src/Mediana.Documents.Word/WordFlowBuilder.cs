// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal class WordFlowBuilder(WordTextLayouter text, CancellationToken token)
    {
        internal IReadOnlyList<WordFlowBlock> Build(IReadOnlyList<WordBlock> blocks, double width)
        {
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
            List<WordFlowBlock> result = [];
            foreach (WordBlock block in blocks)
            {
                token.ThrowIfCancellationRequested();
                switch (block)
                {
                    case WordParagraph paragraph: result.Add(text.Layout(paragraph, width)); break;
                    case WordTable table: result.AddRange(new WordTableLayout(this, token).Build(table, width)); break;
                    default: throw new NotSupportedException("Unsupported Word block layout.");
                }
            }
            return result.AsReadOnly();
        }

        internal static (IReadOnlyList<WordPaint> Paint, double Height) Stack(IReadOnlyList<WordFlowBlock> blocks)
        {
            List<WordPaint> result = [];
            double y = 0, after = 0;
            foreach (WordFlowBlock block in blocks)
            {
                y += Math.Max(after, block.Before);
                foreach (WordLine line in block.Lines)
                {
                    result.Add(new WordGroupPaint(line.Paint, 0, y));
                    y += line.Height;
                }
                after = block.After;
            }
            return (result.AsReadOnly(), y + after);
        }
    }
}

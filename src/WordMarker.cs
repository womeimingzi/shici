using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace Shici
{
    /// <summary>An English word located in one of the two text views.</summary>
    internal sealed class WordSpot
    {
        internal string Word;
        internal TextBox Plain; internal int Start, Length;          // in the plain text views
        internal RichTextBox Rich; internal TextPointer From, To;    // in the bilingual view
    }

    /// <summary>
    /// Shows which word a click will look up: a light highlight and a hand cursor under the mouse,
    /// and a stronger, underlined highlight on the word whose card is open. Hover and click use the
    /// same <see cref="Locate"/>, so the highlighted word is always the one that will be looked up.
    /// </summary>
    internal sealed class WordMarker
    {
        private readonly Canvas layer;
        private readonly Border hover, active;
        private readonly TextBox plain;
        private readonly RichTextBox rich;
        private WordSpot activeSpot;

        internal WordMarker(Canvas layer, Border hover, Border active, TextBox plain, RichTextBox rich)
        {
            this.layer = layer; this.hover = hover; this.active = active; this.plain = plain; this.rich = rich;
            foreach (Control box in new Control[] { plain, rich })
            {
                Control target = box;
                box.MouseMove += (s, e) => Hover(target, e);
                box.MouseLeave += (s, e) => EndHover(target);
                box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => { hover.Visibility = Visibility.Collapsed; Refresh(); }));
                box.SizeChanged += (s, e) => Refresh();
                box.IsVisibleChanged += (s, e) => { hover.Visibility = Visibility.Collapsed; Refresh(); };
            }
            plain.TextChanged += (s, e) => { if (activeSpot != null && activeSpot.Plain != null) ClearActive(); };
        }

        /// <summary>The word under <paramref name="point"/> (relative to <paramref name="box"/>), or null over blanks, punctuation and Chinese.</summary>
        internal static WordSpot Locate(Control box, Point point)
        {
            var text = box as TextBox;
            if (text != null)
            {
                // Strict: the character under the pointer itself must belong to a word, so blanks never pick a neighbour.
                int index = text.GetCharacterIndexFromPoint(point, false);
                if (index < 0 || index >= text.Text.Length || WordCard.WordAt(text.Text[index].ToString(), 0) == null) return null;
                int start, length;
                if (!WordCard.WordSpan(text.Text, index, out start, out length)) return null;
                return new WordSpot { Word = text.Text.Substring(start, length), Plain = text, Start = start, Length = length };
            }
            var rich = box as RichTextBox;
            if (rich != null)
            {
                // GetPositionFromPoint returns the nearest caret position, which may sit just after the word.
                TextPointer position = rich.GetPositionFromPoint(point, false);
                if (position == null) return null;
                string before = position.GetTextInRun(LogicalDirection.Backward), after = position.GetTextInRun(LogicalDirection.Forward);
                int start, length;
                if (!WordCard.WordSpan(before + after, before.Length, out start, out length)) return null;
                TextPointer from = position.GetPositionAtOffset(start - before.Length);
                TextPointer to = from == null ? null : from.GetPositionAtOffset(length);
                if (to == null) return null;
                return new WordSpot { Word = (before + after).Substring(start, length), Rich = rich, From = from, To = to };
            }
            return null;
        }

        private void Hover(Control box, MouseEventArgs e)
        {
            // While dragging a selection, show the normal text cursor and no word highlight.
            WordSpot spot = e.LeftButton == MouseButtonState.Pressed ? null : Locate(box, e.GetPosition(box));
            if (spot == null || !Place(hover, spot)) { EndHover(box); return; }
            box.Cursor = Cursors.Hand; box.ForceCursor = true;
        }

        private void EndHover(Control box)
        {
            hover.Visibility = Visibility.Collapsed;
            box.Cursor = null; box.ForceCursor = false;
        }

        internal void SetActive(WordSpot spot) { activeSpot = spot; Refresh(); }

        internal void ClearActive() { activeSpot = null; active.Visibility = Visibility.Collapsed; }

        /// <summary>Re-positions the active mark after scrolling, resizing, or switching views.</summary>
        internal void Refresh()
        {
            if (activeSpot == null) return;
            if (activeSpot.Rich != null && activeSpot.From.Parent != null && !ReferenceEquals(activeSpot.Rich.Document, Document(activeSpot.From))) { ClearActive(); return; }
            if (!Place(active, activeSpot)) active.Visibility = Visibility.Collapsed;
        }

        private static FlowDocument Document(TextPointer pointer)
        {
            DependencyObject node = pointer.Parent;
            while (node != null && !(node is FlowDocument)) node = LogicalTreeHelper.GetParent(node);
            return node as FlowDocument;
        }

        private bool Place(Border mark, WordSpot spot)
        {
            Control box = spot.Plain != null ? (Control)spot.Plain : spot.Rich;
            if (box == null || box.Visibility != Visibility.Visible) { mark.Visibility = Visibility.Collapsed; return false; }
            Rect first, last;
            try
            {
                if (spot.Plain != null)
                {
                    if (spot.Start + spot.Length > spot.Plain.Text.Length) return false;
                    first = spot.Plain.GetRectFromCharacterIndex(spot.Start);
                    last = spot.Plain.GetRectFromCharacterIndex(spot.Start + spot.Length - 1, true);
                }
                else
                {
                    first = spot.From.GetCharacterRect(LogicalDirection.Forward);
                    last = spot.To.GetCharacterRect(LogicalDirection.Backward);
                }
            }
            catch (InvalidOperationException) { mark.Visibility = Visibility.Collapsed; return false; } // layout not ready
            if (first.IsEmpty || last.IsEmpty || Math.Abs(first.Top - last.Top) > 1 || last.Right <= first.Left)
            {
                mark.Visibility = Visibility.Collapsed; return false;
            }
            Point origin = box.TranslatePoint(new Point(first.Left, first.Top), layer);
            Canvas.SetLeft(mark, origin.X - 2);
            Canvas.SetTop(mark, origin.Y);
            mark.Width = last.Right - first.Left + 4;
            mark.Height = first.Height;
            mark.Visibility = Visibility.Visible;
            return true;
        }
    }
}

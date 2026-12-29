using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace QuickSnip
{
    internal static class SiteHighlight
    {
        static string lastQuery;
        static string[] lastTerms;
        static string[] TermsOf(string query)
        {
            string q = query ?? "";
            if (lastTerms != null && string.Equals(lastQuery, q, StringComparison.Ordinal)) return lastTerms;
            lastQuery = q;
            lastTerms = Store.SplitSearchTerms(q);
            return lastTerms;
        }
        const TextFormatFlags MeasureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static int Measure(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return TextRenderer.MeasureText(g, text, font, new Size(int.MaxValue, int.MaxValue), MeasureFlags).Width;
        }
        static string Fit(Graphics g, string text, Font font, int maxW)
        {
            if (maxW <= 0) return "";
            if (Measure(g, text, font) <= maxW) return text;
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Measure(g, text.Substring(0, mid) + "…", font) <= maxW) lo = mid;
                else hi = mid - 1;
            }
            int cut = Math.Max(0, lo);
            if (cut > 0 && char.IsHighSurrogate(text[cut - 1])) cut--;
            return text.Substring(0, cut) + "…";
        }
        public static void Draw(Graphics g, string text, Font font, Rectangle rect, Color normal, string query, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return;
            string[] terms = TermsOf(query);
            if (terms.Length == 0) { TextRenderer.DrawText(g, text, font, rect, normal, flags); return; }
            string fit = Fit(g, text, font, rect.Width);
            if (fit.Length == 0) return;
            List<string> parts = new List<string>();
            List<bool> hit = new List<bool>();
            int pos = 0;
            while (pos < fit.Length)
            {
                int bestAt = -1, bestLen = 0;
                for (int k = 0; k < terms.Length; k++)
                {
                    int at = fit.IndexOf(terms[k], pos, StringComparison.OrdinalIgnoreCase);
                    if (at < 0) continue;
                    if (bestAt < 0 || at < bestAt || (at == bestAt && terms[k].Length > bestLen))
                    {
                        bestAt = at; bestLen = terms[k].Length;
                    }
                }
                if (bestAt < 0) { parts.Add(fit.Substring(pos)); hit.Add(false); break; }
                if (bestAt > pos) { parts.Add(fit.Substring(pos, bestAt - pos)); hit.Add(false); }
                parts.Add(fit.Substring(bestAt, bestLen)); hit.Add(true);
                pos = bestAt + bestLen;
            }
            bool anyHit = false;
            for (int i = 0; i < hit.Count; i++) if (hit[i]) { anyHit = true; break; }
            if (!anyHit)
            {
                TextRenderer.DrawText(g, fit, font, rect, normal, flags & ~TextFormatFlags.EndEllipsis);
                return;
            }
            TextFormatFlags df = (flags & ~TextFormatFlags.EndEllipsis) | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            int x = rect.X;
            for (int i = 0; i < parts.Count; i++)
            {
                string seg = parts[i];
                int w = Measure(g, seg, font);
                if (hit[i])
                {
                    Rectangle bg = new Rectangle(x, rect.Y + Math.Max(0, (rect.Height - Theme.Px(18)) / 2), w, Math.Min(rect.Height, Theme.Px(18)));
                    Theme.FillRound(g, bg, Theme.Px(3), Theme.AccentSoft);
                }
                TextRenderer.DrawText(g, seg, font, new Rectangle(x, rect.Y, w + 2, rect.Height), hit[i] ? Theme.Accent : normal, df);
                x += w;
            }
        }
    }
}

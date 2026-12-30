using System.Globalization;
using System.Text;

namespace Tanque;

/// <summary>Tela de baixa resolução: cada elemento é um pixel 0xAARRGGBB.</summary>
public class PixelCanvas(int width, int height)
{
    public readonly int W = width, H = height;
    public readonly uint[] Px = new uint[width * height];
    int _cx0, _cy0, _cx1 = width, _cy1 = height;

    public void Clip(int x, int y, int w, int h) => (_cx0, _cy0, _cx1, _cy1) = (x, y, x + w, y + h);
    public void NoClip() => (_cx0, _cy0, _cx1, _cy1) = (0, 0, W, H);

    public void Dot(int x, int y, uint c)
    {
        if (x >= _cx0 && y >= _cy0 && x < _cx1 && y < _cy1) Px[y * W + x] = 0xFF000000 | c;
    }

    public void Rect(int x, int y, int w, int h, uint c)
    {
        for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) Dot(i, j, c);
    }

    /// <summary>Retângulo com contorno e cantos cortados.</summary>
    public void Box(int x, int y, int w, int h, uint fill, uint line)
    {
        Rect(x + 1, y, w - 2, h, line);
        Rect(x, y + 1, w, h - 2, line);
        Rect(x + 1, y + 1, w - 2, h - 2, fill);
    }

    // ---- Fonte própria: letras de 5 linhas, com 2 linhas extras acima para acentos ----

    static readonly Dictionary<char, string[]> Font = Build();

    static Dictionary<char, string[]> Build()
    {
        const string src = """
            A 010/101/111/101/101
            B 110/101/110/101/110
            C 011/100/100/100/011
            D 110/101/101/101/110
            E 111/100/110/100/111
            F 111/100/110/100/100
            G 0111/1000/1011/1001/0111
            H 101/101/111/101/101
            I 1/1/1/1/1
            J 001/001/001/101/010
            K 101/101/110/101/101
            L 100/100/100/100/111
            M 10001/11011/10101/10001/10001
            N 1001/1101/1011/1001/1001
            O 010/101/101/101/010
            P 110/101/110/100/100
            Q 0110/1001/1001/1010/0101
            R 110/101/110/101/101
            S 011/100/010/001/110
            T 111/010/010/010/010
            U 101/101/101/101/111
            V 101/101/101/101/010
            W 10001/10001/10101/11011/10001
            X 101/101/010/101/101
            Y 101/101/010/010/010
            Z 111/001/010/100/111
            0 111/101/101/101/111
            1 01/11/01/01/01
            2 110/001/010/100/111
            3 110/001/010/001/110
            4 101/101/111/001/001
            5 111/100/110/001/110
            6 011/100/111/101/111
            7 111/001/010/010/010
            8 111/101/111/101/111
            9 111/101/111/001/110
            . 0/0/0/0/1
            , 00/00/00/01/10
            : 0/1/0/1/0
            ! 1/1/1/0/1
            ? 110/001/010/000/010
            - 000/000/111/000/000
            _ 000/000/000/000/111
            + 000/010/111/010/000
            / 001/001/010/100/100
            ( 01/10/10/10/01
            ) 10/01/01/01/10
            ' 1/1/0/0/0
            * 000/101/010/101/000
            % 101/001/010/100/101
            """;
        var d = src.Split('\n').Select(l => l.Trim()).ToDictionary(l => l[0], l => l[2..].Split('/', StringSplitOptions.RemoveEmptyEntries));
        d['·'] = ["0", "0", "1", "0", "0"];
        return d;
    }

    static IEnumerable<(char Ch, List<char> Marks)> Glyphs(string s)
    {
        (char, List<char>)? cur = null;
        foreach (var c in s.ToUpperInvariant().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) { cur?.Item2.Add(c); continue; }
            if (cur is { } done) yield return done;
            cur = (c, []);
        }
        if (cur is { } last) yield return last;
    }

    static int Advance(char c) => c == ' ' ? 3 : Font.TryGetValue(c, out var g) ? g[0].Length + 1 : 0;

    public static int TextWidth(string s) => Math.Max(0, Glyphs(s).Sum(g => Advance(g.Ch)) - 1);

    /// <summary>y é o topo da letra; acentos ocupam y-2 e y-1.</summary>
    public void Text(string s, int x, int y, uint c)
    {
        foreach (var (ch, marks) in Glyphs(s))
        {
            if (Font.TryGetValue(ch, out var g))
            {
                int w = g[0].Length, m = x + w / 2;
                for (int j = 0; j < 5; j++) for (int i = 0; i < w; i++) if (g[j][i] == '1') Dot(x + i, y + j, c);
                foreach (var mark in marks)
                    switch (mark)
                    {
                        case '\u0301': Dot(m + 1, y - 2, c); Dot(m, y - 1, c); break;
                        case '\u0300': Dot(m - 1, y - 2, c); Dot(m, y - 1, c); break;
                        case '\u0302': Dot(m, y - 2, c); Dot(m - 1, y - 1, c); Dot(m + 1, y - 1, c); break;
                        case '\u0303': Dot(m - 1, y - 1, c); Dot(m, y - 2, c); Dot(m + 1, y - 2, c); break;
                        case '\u0308': Dot(m - 1, y - 2, c); Dot(m + 1, y - 2, c); break;
                        case '\u0327': Dot(m, y + 5, c); break;
                    }
            }
            x += Advance(ch);
        }
    }
}

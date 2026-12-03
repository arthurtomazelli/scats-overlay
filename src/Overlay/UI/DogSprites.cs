using System.Windows.Media;

namespace Overlay.UI;

/// <summary>
/// The secret alternative to the cat: a pixel-art dog, drawn on the same grids as the cat's poses
/// so every pose, the tail and the gallop slot straight into <see cref="CatView"/>.
/// '#' is body (tinted like the cat), 'x' an ear, 'n' the nose, 't' the tail, 'e' an eye hole.
/// </summary>
internal static class DogSprites
{
    public static readonly Brush Ear = Freeze(new SolidColorBrush(Color.FromRgb(205, 187, 151)));
    public static readonly Brush Nose = Freeze(new SolidColorBrush(Color.FromRgb(90, 64, 59)));
    // The ears' color, a little less saturated.
    public static readonly Brush Tail = Freeze(new SolidColorBrush(Color.FromRgb(210, 196, 170)));

    /// <summary>The paw row of the peeking pose: a row lower than the cat's, to fit the chin.</summary>
    public const int PeekEdgeRow = 7;

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }

    public static readonly string[] Sitting =
    [
        "...#######........",
        "..#########.......",
        ".x#########x......",
        ".x##e###e##x......",
        ".x#########x......",
        ".x####n####x......",
        ".x.#######.x......",
        "..#########.......",
        ".###########......",
        ".###########......",
        ".###########......",
        ".###########......",
        ".####...####......",
    ];

    // Sitting, flattened: two rows shorter, a block wider on each side, ears pushed out.
    public static readonly string[] Squished =
    [
        "..................",
        "..................",
        "..#########.......",
        ".###########......",
        "x###########x.....",
        "x##e#####e##x.....",
        "x#####n#####x.....",
        ".###########......",
        "#############.....",
        "#############.....",
        "#############.....",
        "#############.....",
        "####.....####.....",
    ];

    // Head over the edge, paws on row 7 (PeekEdgeRow), a row lower than the cat for the chin.
    public static readonly string[] Peeking =
    [
        "...#######........",
        "..#########.......",
        ".x#########x......",
        ".x##e###e##x......",
        ".x#########x......",
        ".x####n####x......",
        ".x.#######.x......",
        "..###...###.......",
        "..................",
        "..................",
        "..................",
        "..................",
        "..................",
    ];

    public static readonly string[] SquishedPeeking =
    [
        "..................",
        "..#########.......",
        ".###########......",
        "x###########x.....",
        "x##e#####e##x.....",
        "x#####n#####x.....",
        "x.#########.x.....",
        ".###.....###......",
        "..................",
        "..................",
        "..................",
        "..................",
        "..................",
    ];

    // Lying down, head on the left, a rounded back behind it.
    public static readonly string[] Sleeping =
    [
        "..................",
        "..................",
        "..................",
        "..................",
        "..................",
        "..................",
        "...#####..........",
        "..#######.........",
        ".x#e###e#x........",
        ".x###n###x####....",
        "..##############..",
        ".###############..",
        ".###############..",
    ];

    // Sitting, the tail is three blocks tall and one wide, standing on the ground by the body.
    public static readonly (int R, int C)[][] TailPoses =
    [
        [(10, 13), (11, 12), (12, 12)],   // resting: tip leaning out, touching the ground
        [(12, 12), (12, 13), (12, 14), (11, 14)],   // wag: lying along the ground, tip up (an inverted L)
    ];

    public static readonly (int R, int C)[][] SleepingTailPoses =
    [
        [(12, 16), (12, 17)], // flat
        [(12, 16), (11, 17)], // tip lifted
    ];

    // A gallop, side view facing left: the cat's eight-frame stride (rear up, launch, stretch,
    // extended = index 3 = the leap, front land, gather, compact, front lift) with a dog's head,
    // floppy ear and fluffy tail.
    public static readonly string[][] RunFrames =
    [
        [
            "........................",
            "........................",
            "...#####................",
            "..#######...............",
            "..######x...............",
            "..#e##e#x...............",
            "..n######...............",
            "...#######..............",
            "......######............",
            "......#######....tt.....",
            "......#########tt.......",
            "......#########.........",
            ".....##..######.........",
            "...........####.........",
            ".............##.........",
            ".............##.........",
            "..............##........",
        ],
        [
            "........................",
            "........................",
            "........................",
            "...#####................",
            "..#######...............",
            "..######x...............",
            "..#e##e#x...............",
            "..n######...............",
            "...########.............",
            "......########..........",
            "......#########ttt......",
            "......#########.........",
            "....###########.........",
            "..........#####.........",
            ".............##.........",
            "..............###.......",
            "................##......",
        ],
        [
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "..#####.................",
            ".#######................",
            ".######x................",
            ".#e##e#x................",
            ".n#########......t......",
            "..#############tt.......",
            ".....##########.........",
            ".....##########.........",
            "....###########.........",
            "..####....######........",
            "...##..........####.....",
            "................##......",
        ],
        [
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "..#####.................",
            ".#######................",
            ".######x................",
            ".#e##e#x................",
            ".n#############.........",
            "..###############ttt....",
            ".....##########.........",
            ".....##########.........",
            ".....############.......",
            "..#####........####.....",
            ".####..............##...",
        ],
        [
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "..#####.................",
            ".#######................",
            ".######x................",
            ".#e##e#x................",
            ".n#############ttt......",
            "..#############.........",
            ".....##########.........",
            ".....##########.........",
            ".....############.......",
            ".....##........###......",
            "....###.................",
        ],
        [
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "..#####.................",
            ".#######................",
            ".######x................",
            ".#e##e#x.........t......",
            ".n#############tt.......",
            "..#############.........",
            ".....##########.........",
            ".....##########.........",
            ".....##########.........",
            "......#.#.....##........",
            "......###.....##........",
        ],
        [
            "........................",
            "........................",
            "........................",
            "........................",
            "........................",
            "..#####.................",
            ".#######................",
            ".######x................",
            ".#e##e#x................",
            ".n#########......t......",
            "..#############tt.......",
            ".....##########.........",
            ".....##########.........",
            ".....##########.........",
            "......###.#####.........",
            ".......##...###.........",
            "........##..##..........",
        ],
        [
            "........................",
            "........................",
            "........................",
            "...#####................",
            "..#######...............",
            "..######x...............",
            "..#e##e#x...............",
            "..n######...............",
            "...########.......t.....",
            "......########..tt......",
            "......#########t........",
            "......#########.........",
            "....###########.........",
            ".....#....#####.........",
            ".............##.........",
            ".............##.........",
            ".............##.........",
        ],
    ];

    // ---- Zeus: the same dog, in a black and white shih tzu's colors ----
    // Head cells: h the dark fur; g/G the two greys (light, dark) ringing the white goatee; w the white goatee and moustache; E an eye (black with a glint, the head's grey when shut).
    private static Brush Fur(int r, int g, int b) => Freeze(new SolidColorBrush(Color.FromRgb((byte)r, (byte)g, (byte)b)));
    private static readonly Brush FurDark = Fur(34, 33, 40), FurMid = Fur(58, 56, 64), FurLight = Fur(100, 98, 108);
    private static readonly Brush RingLight = Fur(176, 174, 178), RingDark = Fur(118, 116, 124);
    /// <summary>The little white shine in the corner of an open eye.</summary>
    public static readonly Brush Glint = FurWhiteBrush();
    private static Brush FurWhiteBrush() => Freeze(new SolidColorBrush(Color.FromArgb(150, 250, 250, 250))); // see-through, so the eye shows a little
    private static readonly Brush EyeBlack = Fur(10, 10, 14);
    private static readonly Brush FurWhite = Fur(240, 238, 234);
    private static readonly Brush FurHalf = Fur(149, 147, 149); // halfway between FurMid and FurWhite
    public static readonly Brush ZeusEar = Fur(30, 29, 36);
    public static readonly Brush ZeusNose = Fur(14, 14, 18);
    public static readonly Brush ZeusTail = Fur(238, 236, 232);

    /// <summary>The brush of one of <see cref="Zeus"/>'s head cells, or null for any other cell. Eyes are black, and the head's grey when shut.</summary>
    public static Brush? ZeusBrush(char cell, bool closedEyes) => cell switch
    {
        'j' => FurDark,
        'h' => FurMid,
        'k' => FurLight,
        'g' => RingLight,
        'G' => RingDark,
        'w' => FurWhite,
        'm' => FurHalf,
        'E' => closedEyes ? FurMid : EyeBlack, // black eyes (with a glint, see Glint) that shut to the head's grey
        _ => null,
    };

    private static readonly Dictionary<string[], string[]> ZeusCache = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Zeus's version of a dog grid: the head's body cells become dark fur in a few tones, a small
    /// white goatee and moustache around the nose is ringed by grey, and the eyes are white.
    /// Everything below the head is unchanged (the body color).
    /// </summary>
    public static string[] Zeus(string[] grid)
    {
        lock (ZeusCache)
        {
            if (ZeusCache.TryGetValue(grid, out var done)) return done;
            int eyeRow = Array.FindIndex(grid, l => l.Contains('e'));
            int noseRow = Array.FindIndex(grid, l => l.Contains('n'));
            var rows = grid.Select(l => l.ToCharArray()).ToArray();
            if (eyeRow >= 0 && noseRow >= 0)
            {
                int lastEar = grid[eyeRow].LastIndexOf('x');
                int nc = grid[noseRow].IndexOf('n');
                bool Head(int r) => r >= 0 && r < grid.Length && (r <= noseRow || (r == noseRow + 1 && grid[r].Contains('x')));
                // Only dark-fur cells get repainted (the head was filled with 'h' just above).
                void Set(int r, int c, char to)
                {
                    if (Head(r) && c >= 0 && c <= lastEar && c < rows[r].Length && rows[r][c] == 'h') rows[r][c] = to;
                }
                for (int r = 0; r < rows.Length; r++)
                {
                    if (!Head(r)) continue;
                    for (int c = 0; c < rows[r].Length && c <= lastEar; c++)
                    {
                        if (rows[r][c] == '#') rows[r][c] = 'h';
                        else if (rows[r][c] == 'e') rows[r][c] = 'E';
                    }
                }
                // The white blaze between the eyes, from the top of the head down to the eyes.
                // Fading in at the top (halfway between the dark fur and the white), grey between the eyes.
                Set(eyeRow - 2, nc, 'm');
                Set(eyeRow - 1, nc, 'w');
                Set(eyeRow, nc, 'g');
                // The goatee and moustache: white around the nose and on the chin, ringed by grey.
                char Ring(int r, int c) => (r * 2 + c) % 3 == 0 ? 'G' : 'g';
                for (int c = nc - 1; c <= nc + 1; c++) Set(noseRow - 1, c, Ring(noseRow - 1, c));
                foreach (int c in new[] { nc - 2, nc + 2 }) Set(noseRow, c, Ring(noseRow, c));
                foreach (int c in new[] { nc - 3, nc + 3 }) Set(noseRow + 1, c, Ring(noseRow + 1, c));
                foreach (int c in new[] { nc - 1, nc + 1 }) Set(noseRow, c, 'w');
                for (int c = nc - 2; c <= nc + 2; c++) Set(noseRow + 1, c, 'w');
            }
            var result = rows.Select(r => new string(r)).ToArray();
            ZeusCache[grid] = result;
            return result;
        }
    }

    // Things the dog "types" in its thought bubble. Keep within CatView's MaxBubbleChars (14).
    public static readonly string[] Phrases =
    [
        "woof", "au au!", "bark()", "ls ~/bones", "sudo walk", "fetch --ball", "sniff sniff",
        "ping human", "chmod +treat", "while(1) wag", "flash --good", ":3",
    ];
}

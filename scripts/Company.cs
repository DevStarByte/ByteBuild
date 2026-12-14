using System.Diagnostics;
using System.Linq;

// The player's company. Pure state like Construction; CompanyLogo draws it.
public class Company
{
    public const int MaxName = 28;
    public const int Shapes = 4, Colors = 6, Marks = 7; // see CompanyLogo for what each index looks like

    public string Name = "Northgate Builders";
    public int Shape, Color, Mark; // Mark 0 = initials, others are trade icons

    // Two letters for the logo: first letters of the first two words, or the first two letters of a single word.
    public string Initials
    {
        get
        {
            var words = Name.Split(' ', System.StringSplitOptions.RemoveEmptyEntries)
                .Where(w => char.IsLetterOrDigit(w[0])).ToArray();
            if (words.Length == 0) return "";
            if (words.Length == 1) return words[0][..System.Math.Min(2, words[0].Length)].ToUpperInvariant();
            return $"{words[0][0]}{words[1][0]}".ToUpperInvariant();
        }
    }

    public static void SelfCheck()
    {
        Trace.Assert(new Company { Name = "Northgate Builders" }.Initials == "NB", "two words");
        Trace.Assert(new Company { Name = "  miller & sons " }.Initials == "MS", "skips symbols and spaces");
        Trace.Assert(new Company { Name = "Bauer" }.Initials == "BA", "one word");
        Trace.Assert(new Company { Name = "X" }.Initials == "X", "one letter");
        Trace.Assert(new Company { Name = " & " }.Initials == "", "nothing usable");
    }
}

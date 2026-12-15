using System.Text.RegularExpressions;

namespace OpenCnc.Core;

public static partial class FanucProgramHeader
{
    public static MatchCollection FindAll(string text) => Header().Matches(text);

    [GeneratedRegex(@"(?im)(?:^|(?<=\r))[ \t]*%?[ \t]*(?:N[0-9]+[ \t]*)?(?:O[ \t]*(?<number>[0-9]{1,8})(?=[\s(;A-Z]|$)|<(?<name>[^<>\r\n]{1,32})>(?=[\s(;]|$))", RegexOptions.CultureInvariant)]
    private static partial Regex Header();
}

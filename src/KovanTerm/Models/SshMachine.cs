using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace KovanTerm.Models;

/// <summary>
/// A machine reached over SSH that terminals can run on. <see cref="Destination"/> is what <c>ssh</c> is given: a host
/// from <c>~/.ssh/config</c>, <c>user@host</c>, or <c>ssh://user@host:port</c>. No password or key is stored; ssh
/// finds those itself.
/// </summary>
public sealed partial record SshMachine(string Name, string Destination)
{
    /// <summary>Part of the machine's profile ids (<c>claude-ssh-&lt;id&gt;</c>): the name in lower case, other characters as <c>-</c>.</summary>
    [JsonIgnore]
    public string Id
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var c in Name.ToLowerInvariant())
                sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
            return sb.ToString().Trim('-') is { Length: > 0 } id ? id : "machine";
        }
    }

    /// <summary>
    /// Can <paramref name="destination"/> be handed to ssh? Only the characters of a host, a user and an
    /// <c>ssh://</c> address, and never a leading <c>-</c>, which ssh would read as an option.
    /// </summary>
    public static bool IsValidDestination(string destination) => DestinationPattern().IsMatch(destination);

    [GeneratedRegex(@"^[A-Za-z0-9_.@:/\[\]%][A-Za-z0-9_.@:/\[\]%-]*$")]
    private static partial Regex DestinationPattern();

    /// <summary>
    /// One machine per line, <c>name = destination</c> or just the destination (which is then its name too). Empty
    /// lines, lines that ssh couldn't take and repeated names are left out.
    /// </summary>
    public static List<SshMachine> Parse(string text)
    {
        var machines = new List<SshMachine>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var at = line.IndexOf('=');
            var destination = (at < 0 ? line : line[(at + 1)..]).Trim();
            var name = at < 0 ? destination : line[..at].Trim();
            if (name.Length == 0) name = destination;
            if (!IsValidDestination(destination)) continue;
            var machine = new SshMachine(name, destination);
            if (machines.All(m => m.Id != machine.Id)) machines.Add(machine);
        }
        return machines;
    }

    /// <summary>The text <see cref="Parse"/> reads back.</summary>
    public static string Format(IEnumerable<SshMachine> machines) =>
        string.Join(Environment.NewLine, machines.Select(m => m.Name == m.Destination ? m.Destination : $"{m.Name} = {m.Destination}"));
}

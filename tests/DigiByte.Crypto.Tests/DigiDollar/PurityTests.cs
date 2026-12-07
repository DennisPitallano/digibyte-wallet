using System.Reflection;
using System.Text.RegularExpressions;
using DigiByte.Crypto.DigiDollar;

namespace DigiByte.Crypto.Tests.DigiDollar;

/// <summary>
/// Spec 015 T058 (FR-012): the DigiDollar builders, signer, reader and calculators stay pure: no network, no clock, no
/// randomness of their own and no file access. Checked two ways: the compiled types reference none of those APIs, and
/// the source has none of those calls.
/// </summary>
public class PurityTests
{
    private static readonly Type[] DdTypes = typeof(MintBuilder).Assembly.GetTypes()
        .Where(t => t.Namespace is { } ns && (ns == "DigiByte.Crypto.DigiDollar" || ns.StartsWith("DigiByte.Crypto.DigiDollar.", StringComparison.Ordinal)))
        .ToArray();

    private static readonly string[] ForbiddenTypeNames =
    [
        "System.Net.Http.HttpClient",
        "System.Random",
        "System.IO.File",
        "System.IO.Directory",
        "System.IO.FileStream",
        "System.Environment",
    ];

    private static readonly (Type Type, string Member)[] ForbiddenMembers =
    [
        (typeof(DateTime), "get_Now"),
        (typeof(DateTime), "get_UtcNow"),
        (typeof(DateTimeOffset), "get_Now"),
        (typeof(DateTimeOffset), "get_UtcNow"),
    ];

    private static DateTime ReadsTheClock() => DateTime.UtcNow;

    [Fact]
    public void TheIlScanner_SeesAClockCall() =>
        Assert.Contains(CalledMembers(typeof(PurityTests).GetMethod(nameof(ReadsTheClock), BindingFlags.NonPublic | BindingFlags.Static)!),
            m => m.DeclaringType == typeof(DateTime) && m.Name == "get_UtcNow");

    [Fact]
    public void TheNamespaceHasTypes() => Assert.Contains(typeof(VaultReader), DdTypes);

    [Fact]
    public void NoFieldPropertyOrParameter_UsesAForbiddenType()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var bad = new List<string>();
        foreach (var t in DdTypes)
        {
            var used = t.GetFields(all).Select(f => f.FieldType)
                .Concat(t.GetProperties(all).Select(p => p.PropertyType))
                .Concat(t.GetMethods(all).SelectMany(m => m.GetParameters().Select(p => p.ParameterType).Append(m.ReturnType)))
                .Concat(t.GetConstructors(all).SelectMany(c => c.GetParameters().Select(p => p.ParameterType)));
            bad.AddRange(used.Where(u => u.FullName is { } n && ForbiddenTypeNames.Contains(n)).Select(u => $"{t.Name}: {u.FullName}"));
        }
        Assert.Empty(bad);
    }

    [Fact]
    public void NoMethodBody_CallsAForbiddenApi()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var bad = new List<string>();
        foreach (var t in DdTypes)
        foreach (var m in t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)))
        foreach (var called in CalledMembers(m))
        {
            if (called.DeclaringType?.FullName is { } dt && ForbiddenTypeNames.Contains(dt))
                bad.Add($"{t.Name}.{m.Name} → {dt}.{called.Name}");
            if (ForbiddenMembers.Any(f => f.Type == called.DeclaringType && f.Member == called.Name))
                bad.Add($"{t.Name}.{m.Name} → {called.DeclaringType!.Name}.{called.Name}");
        }
        Assert.Empty(bad);
    }

    /// <summary>
    /// The members a method body references through call, callvirt, newobj, ldfld/ldsfld and ldftn tokens. The IL is walked
    /// opcode by opcode so operand bytes are never read as tokens.
    /// </summary>
    private static IEnumerable<MemberInfo> CalledMembers(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray();
        if (il is null) yield break;
        var i = 0;
        while (i < il.Length)
        {
            System.Reflection.Emit.OpCode op;
            if (il[i] == 0xFE) { op = TwoByte[il[i + 1]]; i += 2; }
            else { op = OneByte[il[i]]; i += 1; }

            var size = OperandSize(op, il, i);
            if (op.OperandType is System.Reflection.Emit.OperandType.InlineMethod or System.Reflection.Emit.OperandType.InlineField
                or System.Reflection.Emit.OperandType.InlineTok)
            {
                MemberInfo? member = null;
                try
                {
                    member = method.Module.ResolveMember(BitConverter.ToInt32(il, i),
                        method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (ArgumentException) { }
                if (member is not null) yield return member;
            }
            i += size;
        }
    }

    private static readonly System.Reflection.Emit.OpCode[] OneByte = new System.Reflection.Emit.OpCode[256];
    private static readonly System.Reflection.Emit.OpCode[] TwoByte = new System.Reflection.Emit.OpCode[256];

    static PurityTests()
    {
        foreach (var f in typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var op = (System.Reflection.Emit.OpCode)f.GetValue(null)!;
            var v = (ushort)op.Value;
            if (op.Size == 1) OneByte[v] = op; else TwoByte[v & 0xFF] = op;
        }
    }

    private static int OperandSize(System.Reflection.Emit.OpCode op, byte[] il, int at) => op.OperandType switch
    {
        System.Reflection.Emit.OperandType.InlineNone => 0,
        System.Reflection.Emit.OperandType.ShortInlineBrTarget or System.Reflection.Emit.OperandType.ShortInlineI
            or System.Reflection.Emit.OperandType.ShortInlineVar => 1,
        System.Reflection.Emit.OperandType.InlineVar => 2,
        System.Reflection.Emit.OperandType.InlineI8 or System.Reflection.Emit.OperandType.InlineR => 8,
        System.Reflection.Emit.OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, at),
        _ => 4,
    };

    [Fact]
    public void TheSource_HasNoClockRandomnessNetworkOrFileCalls()
    {
        var dir = SourceDir();
        var forbidden = new Regex(@"\bHttpClient\b|\bDateTime(Offset)?\.(Utc)?Now\b|\bnew\s+Random\b|\bRandom\.Shared\b|\bRandomUtils\b|\bSystem\.IO\.File\b|\bFile\.\w+\(|\bDirectory\.\w+\(|\bEnvironment\.\w+");
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var n = 0; n < lines.Length; n++)
            {
                var code = lines[n].Split("//")[0]; // comments may name what's forbidden
                if (forbidden.IsMatch(code)) bad.Add($"{Path.GetFileName(file)}:{n + 1}: {lines[n].Trim()}");
            }
        }
        Assert.Empty(bad);
    }

    private static string SourceDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(d.FullName, "src", "DigiByte.Crypto", "DigiDollar");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("src/DigiByte.Crypto/DigiDollar not found above the test output.");
    }
}

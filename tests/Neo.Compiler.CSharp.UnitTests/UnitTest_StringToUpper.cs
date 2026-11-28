// Copyright (C) 2015-2026 The Neo Project.
//
// UnitTest_StringToUpper.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Testing;
using Neo.SmartContract.Testing.Exceptions;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Neo.Compiler.CSharp.UnitTests;

[TestClass]
public class UnitTest_StringToUpper
{
    private const string Source = """
        using Neo.SmartContract.Framework;
        using System.ComponentModel;

        public class Contract : SmartContract
        {
            private static int _counter;

            [DisplayName("upper")]
            public static string Upper(string value) => value.ToUpper();

            [DisplayName("upperBytes")]
            public static ByteString UpperBytes(ByteString value)
            {
                string text = value;
                return text.ToUpper();
            }

            [DisplayName("upperTwice")]
            public static string UpperTwice(string value) => value.ToUpper().ToUpper();

            [DisplayName("upperKeepsOriginal")]
            public static string UpperKeepsOriginal(string value)
            {
                string upper = value.ToUpper();
                return value + "|" + upper;
            }

            [DisplayName("upperReceiverOnce")]
            public static string UpperReceiverOnce(string value)
            {
                return NextValue(value).ToUpper() + _counter;
            }

            [DisplayName("upperNull")]
            public static string UpperNull()
            {
                string? value = null;
                return value!.ToUpper();
            }

            [DisplayName("enumParseIgnoreCase")]
            public static int EnumParseIgnoreCase(string value)
            {
                return (int)System.Enum.Parse(typeof(Color), value, true);
            }

            private static string NextValue(string value)
            {
                _counter++;
                return value;
            }

            public enum Color
            {
                Red = 1,
                Green = 2
            }
        }
        """;

    private static (Compiler.CompilationContext Context, TestEngine Engine, UpperContract Contract) Deploy(CompilationOptions.OptimizationType optimization = CompilationOptions.OptimizationType.All)
    {
        var options = TestHelper.CreateDefaultOptions();
        options.Optimize = optimization;
        var context = TestHelper.CompileSingleContract(Source, options);
        Assert.IsTrue(context.Success, string.Join(Environment.NewLine, context.Diagnostics.Select(p => p.ToString())));
        var engine = new TestEngine(true);
        var contract = engine.Deploy<UpperContract>(context.CreateExecutable(), context.CreateManifest());
        return (context, engine, contract);
    }

    private static byte[] AsciiUpper(byte[] value) =>
        value.Select(b => b is >= (byte)'a' and <= (byte)'z' ? (byte)(b - 32) : b).ToArray();

    private static string AsciiUpper(string value) => Encoding.UTF8.GetString(AsciiUpper(Encoding.UTF8.GetBytes(value)));

    [TestMethod]
    [DataRow(CompilationOptions.OptimizationType.None)]
    [DataRow(CompilationOptions.OptimizationType.Basic)]
    [DataRow(CompilationOptions.OptimizationType.All)]
    public void TestBasicCases(CompilationOptions.OptimizationType optimization)
    {
        var (_, _, contract) = Deploy(optimization);
        string[] values =
        [
            "", "a", "z", "A", "Z", "abc", "ABC", "aBcDeF", "123456", "hello world",
            "abcdefghijklmnopqrstuvwxyz", "`az{", "@AZ[", "a\0b", "\0", "a\tb\r\nc\u001f\u007f",
            "España", "áéíóú", "a😀b", "你好abc", "ÀÉÎ abc ΩΣ", "Straße", "already UPPER 123"
        ];
        foreach (var value in values)
            Assert.AreEqual(AsciiUpper(value), contract.Upper(value), $"Upper({value.Replace("\0", "\\0")})");

        Assert.AreEqual("`AZ{", contract.Upper("`az{"));
        Assert.AreEqual("ABCDEFGHIJKLMNOPQRSTUVWXYZ", contract.Upper("abcdefghijklmnopqrstuvwxyz"));
        Assert.AreEqual("A\0B", contract.Upper("a\0b"));
        Assert.AreEqual("ESPAñA", contract.Upper("España"));
    }

    [TestMethod]
    public void TestAllSingleByteValuesAndPairs()
    {
        var (_, _, contract) = Deploy();
        var all = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();

        foreach (var b in all)
        {
            var input = new[] { b };
            CollectionAssert.AreEqual(AsciiUpper(input), contract.UpperBytes(input), $"byte {b}");
        }

        CollectionAssert.AreEqual(AsciiUpper(all), contract.UpperBytes(all));
        var reversed = all.Reverse().ToArray();
        CollectionAssert.AreEqual(AsciiUpper(reversed), contract.UpperBytes(reversed));

        var random = new Random(20260101);
        for (int i = 0; i < 200; i++)
        {
            var bytes = new byte[random.Next(0, 300)];
            random.NextBytes(bytes);
            CollectionAssert.AreEqual(AsciiUpper(bytes), contract.UpperBytes(bytes), $"random #{i}");
        }
    }

    [TestMethod]
    public void TestSeededRandomStrings()
    {
        var (_, _, contract) = Deploy();
        var random = new Random(12345);
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 `{@[_-éÉñ你好😀";
        var elements = StringInfo.GetTextElementEnumerator(alphabet);
        var pool = new List<string>();
        while (elements.MoveNext()) pool.Add((string)elements.Current);

        for (int i = 0; i < 100; i++)
        {
            var sb = new StringBuilder();
            int length = random.Next(0, 80);
            for (int j = 0; j < length; j++) sb.Append(pool[random.Next(pool.Count)]);
            var value = sb.ToString();
            Assert.AreEqual(AsciiUpper(value), contract.Upper(value), $"random string #{i}");
        }
    }

    [TestMethod]
    public void TestOriginalIsPreservedAndResultIsReusable()
    {
        var (_, _, contract) = Deploy();
        Assert.AreEqual("abc XyZ|ABC XYZ", contract.UpperKeepsOriginal("abc XyZ"));
        Assert.AreEqual("HELLO", contract.UpperTwice("hello"));
        Assert.AreEqual("HELLO", contract.UpperTwice("HELLO"));
    }

    [TestMethod]
    public void TestReceiverIsEvaluatedOnce()
    {
        var (_, _, contract) = Deploy();
        Assert.AreEqual("ABC1", contract.UpperReceiverOnce("abc"));
        var (_, _, other) = Deploy();
        Assert.AreEqual("DEF1", other.UpperReceiverOnce("def"));
    }

    [TestMethod]
    public void TestNullReceiverStillFaults()
    {
        var (_, _, contract) = Deploy();
        Assert.ThrowsExactly<TestException>(() => contract.UpperNull());
    }

    [TestMethod]
    public void TestIndirectConvertToUpperUsers()
    {
        var (_, _, contract) = Deploy();
        Assert.AreEqual(1, contract.EnumParseIgnoreCase("red"));
        Assert.AreEqual(2, contract.EnumParseIgnoreCase("GREEN"));
        Assert.AreEqual(2, contract.EnumParseIgnoreCase("Green"));
    }

    [TestMethod]
    public void TestResultIsByteString()
    {
        var (_, _, contract) = Deploy();
        var result = contract.Upper("abc");
        Assert.AreEqual("ABC", result);
    }

    /// <summary>
    /// Measurement helper. Set NEO_TOUPPER_GAS_REPORT to a file path to write a tab separated report.
    /// </summary>
    [TestMethod]
    public void TestGasReport()
    {
        var path = Environment.GetEnvironmentVariable("NEO_TOUPPER_GAS_REPORT");
        if (string.IsNullOrEmpty(path)) return;

        var (context, engine, contract) = Deploy();
        int scriptSize = context.CreateExecutable().Script.Length;
        int[] lengths = [0, 1, 2, 5, 10, 20, 50, 100, 250, 500, 1000, 5000, 10000];
        var random = new Random(777);

        string Build(string kind, int length)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                sb.Append(kind switch
                {
                    "lower" => (char)('a' + i % 26),
                    "upper" => (char)('A' + i % 26),
                    "half" => i % 2 == 0 ? (char)('a' + i % 26) : (char)('A' + i % 26),
                    "digits" => (char)('0' + i % 10),
                    "unicode" => "éñ你好"[i % 4],
                    _ => "aB3 é_z你Q9"[random.Next(10)]
                });
            }
            return sb.ToString();
        }

        string[] kinds = ["lower", "upper", "half", "digits", "unicode", "mixed"];
        var report = new StringBuilder();

        Dictionary<OpCode, long> Snapshot() => engine.GetCoverage(contract)!.Lines
            .GroupBy(l => l.Instruction.OpCode).ToDictionary(g => g.Key, g => g.Sum(l => (long)l.Hits));

        foreach (var kind in kinds)
        {
            foreach (var length in lengths)
            {
                var value = Build(kind, length);
                var before = Snapshot();
                string? gas;
                try
                {
                    var result = contract.Upper(value);
                    Assert.AreEqual(AsciiUpper(value), result);
                    gas = engine.FeeConsumed.Value.ToString(CultureInfo.InvariantCulture);
                }
                catch (Exception e)
                {
                    gas = "ERR:" + e.GetType().Name;
                }
                var after = Snapshot();
                long Delta(OpCode op) => after.GetValueOrDefault(op) - before.GetValueOrDefault(op);
                long total = after.Values.Sum() - before.Values.Sum();
                report.AppendLine(string.Join('\t', length, kind, gas, total, Delta(OpCode.CAT), Delta(OpCode.PICKITEM),
                    Delta(OpCode.SETITEM), Delta(OpCode.SIZE), Delta(OpCode.CONVERT), scriptSize));
            }
        }

        File.WriteAllText(path, report.ToString());
        File.WriteAllText(path + ".hardforks.txt", string.Join(Environment.NewLine, engine.ProtocolSettings.Hardforks.Select(h => $"{h.Key}={h.Value}")));
    }

    public abstract class UpperContract(SmartContractInitialize initialize)
        : Neo.SmartContract.Testing.SmartContract(initialize)
    {
        [DisplayName("upper")]
        public abstract string? Upper(string value);

        [DisplayName("upperBytes")]
        public abstract byte[]? UpperBytes(byte[] value);

        [DisplayName("upperTwice")]
        public abstract string? UpperTwice(string value);

        [DisplayName("upperKeepsOriginal")]
        public abstract string? UpperKeepsOriginal(string value);

        [DisplayName("upperReceiverOnce")]
        public abstract string? UpperReceiverOnce(string value);

        [DisplayName("upperNull")]
        public abstract string? UpperNull();

        [DisplayName("enumParseIgnoreCase")]
        public abstract int? EnumParseIgnoreCase(string value);
    }
}

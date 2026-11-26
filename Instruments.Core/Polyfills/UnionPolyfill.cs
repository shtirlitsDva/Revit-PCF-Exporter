// C# 15 native unions need two runtime types that ship with .NET 11. Revit 2025 runs on .NET 8,
// so they are defined here. Public and defined ONCE, in this assembly: every assembly that switches
// over a union declared here (the add-in, the tests) references this one and sees these types.
// Delete this file when the add-in moves to a runtime that ships them.
namespace System.Runtime.CompilerServices;

/// <summary>Compiler contract for C# 15 unions: the boxed case value.</summary>
public interface IUnion
{
    object? Value { get; }
}

/// <summary>Compiler marker for C# 15 union declarations.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
public sealed class UnionAttribute : Attribute;

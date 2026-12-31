// QuestShade: .NET 6 needs this spelled out, two of the game's own libraries bring one each and the compiler can't pick.
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.All)] internal sealed class IsUnmanagedAttribute : Attribute { }
}

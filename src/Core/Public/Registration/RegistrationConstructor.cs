using System;

namespace Aura.Core.Api.Registration
{
    // The registration snapshot is a Core concern. Keep serializer dependencies out
    // of the public ABI and leave existing constructors and named arguments intact.
    [AttributeUsage(AttributeTargets.Constructor)]
    internal sealed class RegistrationConstructorAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class RegistrationFieldAttribute : Attribute
    {
        internal string Name { get; }
        internal RegistrationFieldAttribute(string name) => Name = name;
    }
}

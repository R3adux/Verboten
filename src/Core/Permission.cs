using System;

namespace Verboten.Core
{
    [Flags]
    public enum Permission
    {
        None = 0,
        Entry = 1 << 0,
        Use = 1 << 1,
        Containers = 1 << 2,
        Build = 1 << 3,
        Mining = 1 << 4,
        Damage = 1 << 5,
        Manage = 1 << 6,
        Doors = 1 << 7,
        All = Entry | Use | Containers | Build | Mining | Damage | Manage | Doors
    }

    public enum Role
    {
        None = 0,
        Guest = 1,
        Friend = 2,
        Owner = 3,
        Builder = 4,
    }

    public static class Roles
    {
        public static Permission Of(Role role)
        {
            switch (role)
            {
                case Role.Owner: return Permission.All;
                case Role.Friend: case Role.Builder: return Permission.All & ~Permission.Manage;
                case Role.Guest: return Permission.Entry | Permission.Doors;
                default: return Permission.None;
            }
        }

        public static bool TryParse(string text, out Role role)
        {
            role = Role.None;
            if (string.IsNullOrWhiteSpace(text)) return false;
            switch (text.Trim().ToLowerInvariant())
            {
                case "friend": case "freund": role = Role.Friend; return true;
                case "guest": case "gast": role = Role.Guest; return true;
                default: return false;
            }
        }
    }
}

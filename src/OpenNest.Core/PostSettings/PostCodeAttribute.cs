using System;

namespace OpenNest.PostSettings
{
    /// <summary>
    /// Shows a text setting as a row of its section's code table instead of a box of its own. Use it
    /// for the codes a post writes at set places in a program, listed in the order they are written
    /// (<see cref="PostSettingAttribute.Order"/>); keep one group's rows together.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
    public sealed class PostCodeAttribute : Attribute
    {
        public PostCodeAttribute(string group, string when, string summary)
        {
            Group = group;
            When = when;
            Summary = summary;
        }

        /// <summary>The heading the row is listed under, such as "Each cut".</summary>
        public string Group { get; }

        /// <summary>When the code is written, within the group.</summary>
        public string When { get; }

        /// <summary>What the code does, in a few words; the full help is the Description.</summary>
        public string Summary { get; }
    }
}

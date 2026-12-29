// <copyright file="ConversionJobCategory.cs" company="AAllard">License: http://www.gnu.org/licenses/gpl.html GPL version 3.</copyright>

namespace FileConverter.ConversionJobs
{
    /// <summary>
    /// The categories of conversions that have their own limit when the number of simultaneous conversions is automatic.
    /// </summary>
    public enum ConversionJobCategory
    {
        Default,

        /// <summary>
        /// Images are entirely loaded in memory.
        /// </summary>
        Image,

        /// <summary>
        /// Already uses all the cores (videos) or a heavy application (Office).
        /// </summary>
        Heavy,
    }
}

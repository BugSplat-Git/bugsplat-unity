using BugSplatUnity.Runtime.Settings;
using System.Collections.Generic;
using System.Globalization;

namespace BugSplatUnity.Runtime.Util
{
    internal static class ReportPostOptionsExtensions
    {
        public static void SetNullOrEmptyValues(this IReportPostOptions options, IClientSettingsRepository clientSettings)
        {
            if (clientSettings.Attachments?.Count > 0)
            {
                options.AdditionalAttachments.AddRange(clientSettings.Attachments);
            }

            foreach (var attribute in clientSettings.Attributes)
            {
                options.AdditionalAttributes.TryAdd(attribute.Key, attribute.Value);
            }

            if (string.IsNullOrEmpty(options.Description))
            {
                options.Description = clientSettings.Description;
            }

            if (string.IsNullOrEmpty(options.Email))
            {
                options.Email = clientSettings.Email;
            }

            if (string.IsNullOrEmpty(options.Key))
            {
                options.Key = clientSettings.Key;
            }

            if (string.IsNullOrEmpty(options.Notes))
            {
                options.Notes = clientSettings.Notes;
            }

            if (string.IsNullOrEmpty(options.User))
            {
                options.User = clientSettings.User;
            }
        }

        // A copy with its own collections, for adding a report's generated attachments without touching the caller's.
        public static ReportPostOptions Copy(this IReportPostOptions options)
        {
            var copy = new ReportPostOptions
            {
                Description = options.Description,
                Email = options.Email,
                Key = options.Key,
                Notes = options.Notes,
                User = options.User,
                CrashTypeId = options.CrashTypeId
            };
            copy.AdditionalAttachments.AddRange(options.AdditionalAttachments);
            copy.AdditionalFormDataParams.AddRange(options.AdditionalFormDataParams);
            foreach (var attribute in options.AdditionalAttributes)
            {
                copy.AdditionalAttributes[attribute.Key] = attribute.Value;
            }

            return copy;
        }

        public static void SetSuppressedReportCount(this IReportPostOptions options, int suppressedCount)
        {
            if (suppressedCount > 0)
            {
                options.AdditionalAttributes[ShouldPostExceptionImpl.SuppressedReportsAttribute] = suppressedCount.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                // A caller may reuse one options instance, so drop the count from an earlier report.
                options.AdditionalAttributes.Remove(ShouldPostExceptionImpl.SuppressedReportsAttribute);
            }
        }
    }
}

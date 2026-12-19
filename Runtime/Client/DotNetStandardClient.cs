using BugSplatDotNetStandard;
using BugSplatUnity.Runtime.Util;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace BugSplatUnity.Runtime.Client
{
    internal interface IDotNetStandardExceptionClient
    {
        Task<HttpResponseMessage> Post(string stackTrace, IReportPostOptions options = null);
        Task<HttpResponseMessage> Post(Exception ex, IReportPostOptions options = null);
        Task<HttpResponseMessage> Post(FileInfo minidumpFileInfo, IReportPostOptions options = null);
    }

    internal interface IDotNetStandardFeedbackClient
    {
        Task<HttpResponseMessage> PostFeedback(string title, string description, IReportPostOptions options = null);
    }

    internal class DotNetStandardClient : INativeCrashReportClient, IDotNetStandardExceptionClient, IDotNetStandardFeedbackClient
    {
        private readonly BugSplatDotNetStandard.BugSplat _bugsplat;

        public DotNetStandardClient(BugSplatDotNetStandard.BugSplat bugsplat)
        {
            _bugsplat = bugsplat;
        }

        public Task<HttpResponseMessage> Post(string stackTrace, IReportPostOptions options = null)
        {
            return _bugsplat.Post(stackTrace, CreateExceptionPostOptions(options));
        }

        public Task<HttpResponseMessage> Post(Exception ex, IReportPostOptions options = null)
        {
            return _bugsplat.Post(ex, CreateExceptionPostOptions(options));
        }

        public Task<HttpResponseMessage> Post(FileInfo minidumpFileInfo, IReportPostOptions options = null)
        {
            return _bugsplat.Post(minidumpFileInfo, CreateMinidumpPostOptions(options));
        }

        private ExceptionPostOptions CreateExceptionPostOptions(IReportPostOptions options)
        {
            var exceptionPostOptions = new ExceptionPostOptions();
            
            foreach (var attribute in options.AdditionalAttributes) 
            {
                exceptionPostOptions.Attributes.TryAdd(attribute.Key, attribute.Value);
            }

            exceptionPostOptions.Attachments.AddRange(options.AdditionalAttachments);
            exceptionPostOptions.FormDataParams.AddRange(options.AdditionalFormDataParams);
            AddEnvironment(exceptionPostOptions.FormDataParams);
            exceptionPostOptions.Description = options.Description;
            exceptionPostOptions.Email = options.Email;
            exceptionPostOptions.Key = options.Key;
            exceptionPostOptions.Notes = options.Notes;
            exceptionPostOptions.User = options.User;
            exceptionPostOptions.ExceptionType = (BugSplatDotNetStandard.BugSplat.ExceptionTypeId)options.CrashTypeId;
            return exceptionPostOptions;
        }

        internal static void AddEnvironment(List<IFormDataParam> formDataParams)
        {
            if (ReportEnvironment.Current != null && formDataParams.All(param => param.Name != "environment"))
            {
                formDataParams.Add(new FormDataParam { Name = "environment", Content = new StringContent(ReportEnvironment.Current) });
            }
        }

        private MinidumpPostOptions CreateMinidumpPostOptions(IReportPostOptions options)
        {
            var minidumpPostOptions = new MinidumpPostOptions();

            foreach (var attribute in options.AdditionalAttributes)
            {
                minidumpPostOptions.Attributes.TryAdd(attribute.Key, attribute.Value);
            }

            minidumpPostOptions.Attachments.AddRange(options.AdditionalAttachments);
            minidumpPostOptions.FormDataParams.AddRange(options.AdditionalFormDataParams);
            minidumpPostOptions.Description = options.Description;
            minidumpPostOptions.Email = options.Email;
            minidumpPostOptions.Key = options.Key;
            minidumpPostOptions.Notes = options.Notes;
            minidumpPostOptions.User = options.User;
            minidumpPostOptions.MinidumpType = (BugSplatDotNetStandard.BugSplat.MinidumpTypeId)options.CrashTypeId;
            return minidumpPostOptions;
        }

        public Task<HttpResponseMessage> PostFeedback(string title, string description, IReportPostOptions options = null)
        {
            return _bugsplat.PostFeedback(title, description, CreateFeedbackPostOptions(options ?? new ReportPostOptions()));
        }

        private FeedbackPostOptions CreateFeedbackPostOptions(IReportPostOptions options)
        {
            var feedbackPostOptions = new FeedbackPostOptions();

            foreach (var attribute in options.AdditionalAttributes)
            {
                feedbackPostOptions.Attributes.TryAdd(attribute.Key, attribute.Value);
            }

            feedbackPostOptions.Attachments.AddRange(options.AdditionalAttachments);
            feedbackPostOptions.FormDataParams.AddRange(options.AdditionalFormDataParams);
            AddEnvironment(feedbackPostOptions.FormDataParams);
            feedbackPostOptions.Description = options.Description;
            feedbackPostOptions.Email = options.Email;
            feedbackPostOptions.Key = options.Key;
            feedbackPostOptions.Notes = options.Notes;
            feedbackPostOptions.User = options.User;
            return feedbackPostOptions;
        }
    }
}

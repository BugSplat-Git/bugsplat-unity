using BugSplatUnity.Runtime.Client;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;

namespace BugSplatUnity.RuntimeTests.Reporter.Fakes
{
    class FakeDotNetFeedbackClient : IDotNetStandardFeedbackClient
    {
        public List<FakeFeedbackClientPostCall> Calls { get; } = new List<FakeFeedbackClientPostCall>();

        public Action<IReportPostOptions> OnPost { get; set; }

        private readonly Task<HttpResponseMessage> _result;

        public FakeDotNetFeedbackClient(HttpResponseMessage result)
        {
            _result = Task.FromResult(result);
        }

        public FakeDotNetFeedbackClient(Task<HttpResponseMessage> result)
        {
            _result = result;
        }

        public Task<HttpResponseMessage> PostFeedback(string group, string description, IReportPostOptions options = null)
        {
            OnPost?.Invoke(options);
            Calls.Add(
                new FakeFeedbackClientPostCall()
                {
                    Group = group,
                    Description = description,
                    Options = options
                }
            );
            return _result;
        }
    }

    public class FakeFeedbackClientPostCall
    {
        public string Group { get; set; }
        public string Description { get; set; }
        public IReportPostOptions Options { get; set; }
    }
}

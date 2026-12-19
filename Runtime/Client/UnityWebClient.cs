using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using static UnityEngine.Networking.UnityWebRequest;

namespace BugSplatUnity.Runtime.Client
{
    internal interface IDownloadHandler
    {
        string Text { get; }
    }

    internal interface IUnityWebRequest
    {
        UnityWebRequestAsyncOperation SendWebRequest();
        bool Success { get; }
        string Error { get; }
        long ResponseCode { get; }
        IDownloadHandler DownloadHandler { get; }
    }

    internal interface IUnityWebClient
    {
        IUnityWebRequest Post(string url, Dictionary<string, string> formData);
        IUnityWebRequest Post(string url, Dictionary<string, string> formData, string fileName, byte[] file);
    }

    internal class UnityWebClient : IUnityWebClient
    {
        public IUnityWebRequest Post(string url, Dictionary<string, string> formData)
        {
            var request = UnityWebRequest.Post(url, formData);
            return new WrappedUnityWebRequest(request);
        }

        public IUnityWebRequest Post(string url, Dictionary<string, string> formData, string fileName, byte[] file)
        {
            if (file == null)
            {
                return Post(url, formData);
            }

            var form = new WWWForm();
            foreach (var field in formData)
            {
                form.AddField(field.Key, field.Value ?? string.Empty);
            }

            form.AddBinaryData(fileName, file, fileName, "application/octet-stream");
            return new WrappedUnityWebRequest(UnityWebRequest.Post(url, form));
        }
    }

    internal class WrappedUnityWebRequest: IUnityWebRequest
    {
        public bool Success => _request.result == UnityWebRequest.Result.Success;
        public string Error => _request.error;
        public long ResponseCode => _request.responseCode;
        public IDownloadHandler DownloadHandler => new WrappedDownloadHandler(_request.downloadHandler);

        private readonly UnityWebRequest _request;

        public WrappedUnityWebRequest(UnityWebRequest request)
        {
            _request = request;
        }

        public UnityWebRequestAsyncOperation SendWebRequest()
        {
            return _request.SendWebRequest();
        }
    }

    internal class WrappedDownloadHandler : IDownloadHandler
    {
        public string Text => _downloadHandler.text;

        private readonly DownloadHandler _downloadHandler;

        public WrappedDownloadHandler(DownloadHandler downloadHandler)
        {
            _downloadHandler = downloadHandler;
        }
    }
}

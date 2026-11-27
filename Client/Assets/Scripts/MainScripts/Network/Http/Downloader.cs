using System;
using System.Collections.Generic;
using System.IO;
using System.Net;

public class Downloader : Singleton<Downloader>, SingletonInterface
{
    private List<HttpItem> all = new List<HttpItem>();
    private List<HttpItemGroup> group = new List<HttpItemGroup>();
    private int count = 0;
    private int updateId = -1;

    public void Init()
    {

    }
    public void Download(string url, string path, Action<string, byte[]> finish, Action<string, float, float> update = null, int timeout = 10)
    {
        all.Add(new HttpItem(url, path, finish, update, timeout));
        if (updateId < 0) updateId = Driver.Instance.StartUpdate(UpdateProgress);
        CheckHttpQueue();
    }
    public void Download(string[] url, string[] path, Action<string[]> finish, Action<int, int> update = null)
    {
        group.Add(new HttpItemGroup(url, path, finish, update));
        if (updateId < 0) updateId = Driver.Instance.StartUpdate(UpdateProgress);
    }
    public void CheckHttpQueue()
    {
        if (count < GameSetting.downloadLimit && all.Count > 0)
        {
            HttpItem item = all[0];
            all.RemoveAt(0);
            item.Start();
            count++;
        }
    }
    public void UpdateProgress(float t)
    {
        for (int i = 0; i < all.Count; i++)
        {
            all[i].Update();
        }
        for (int i = 0; i < group.Count; i++)
        {
            group[i].Update();
        }
        if (count == 0)
        {
            Driver.Instance.Remove(updateId);
            updateId = -1;
        }
    }

    public class HttpItemGroup
    {
        private int total;
        private Action<string[]> finish;
        private Action<int, int> update;
        private int success;
        private List<string> fail;
        public HttpItemGroup(string[] _url, string[] _path, Action<string[]> _finish, Action<int, int> _update)
        {
            total = _url.Length;
            finish = _finish;
            update = _update;
            for (int i = 0; i < total; i++) Instance.Download(_url[i], _path[i], Finish);
        }
        private void Finish(string url, byte[] bytes)
        {
            if (bytes != null && bytes.Length > 0)
            {
                success++;
            }
            else
            {
                fail.Add(url);
            }
            if (success + fail.Count == total)
            {
                finish(fail.ToArray());
                Instance.group.Remove(this);
            }
        }
        public void Update()
        {
            update?.Invoke(success + fail.Count, total);
        }
        public bool IsFinish()
        {
            return success + fail.Count == total;
        }
    }
    public class HttpItem
    {
        private string url;
        private string path;
        private int timeout;
        private long fileLength;
        private long downloadedLength;
        private Action<string, byte[]> finish;
        private Action<string, float, float> update;
        private byte[] result;
        private int retry = 0;

        public HttpItem(string _url, string _path, Action<string, byte[]> _finish, Action<string, float, float> _update, int _timeout)
        {
            url = _url;
            path = _path;
            timeout = _timeout;
            finish = _finish;
            update = _update;
        }
        public void Start()
        {
            Driver.Instance.StartTask(Request, Finish, priority: 0);
        }
        private void Request(object o)
        {
            var hwr = WebRequest.Create(url) as HttpWebRequest;
            hwr.Timeout = timeout * 1000;
            hwr.Method = WebRequestMethods.File.DownloadFile;
            if (string.IsNullOrEmpty(path))
            {
                try
                {
                    using (var hwb = hwr.GetResponse() as HttpWebResponse)
                    {
                        if (hwb.StatusCode == HttpStatusCode.OK || hwb.StatusCode == HttpStatusCode.PartialContent)
                        {
                            fileLength = hwb.ContentLength;
                            result = new byte[fileLength];
                            using (var stream = hwb.GetResponseStream())
                            {
                                int l = 0;
                                while (l < fileLength)
                                {
                                    int _l = stream.Read(result, l, result.Length - l);
                                    if (_l <= 0) break;
                                    l += _l;
                                    downloadedLength = Math.Max(l, downloadedLength);//·ÀÖ¹½ø¶ÈÌõµ¹ÍË
                                }
                            }
                        }
                    }
                    hwr.Abort();
                }
                catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
                {
                    hwr.Abort();
                    result = null;
                    if (++retry > GameSetting.retryTime) return;
                    Request(null);
                }
                catch (Exception ex)
                {
                    hwr.Abort();
                }
            }
            else
            {
                try
                {
                    var exist = File.Exists(path);
                    long save = exist ? new FileInfo(path).Length : 0;
                    hwr.AddRange(save);
                    using (var hwb = hwr.GetResponse() as HttpWebResponse)
                    {
                        if (hwb.StatusCode == HttpStatusCode.OK && exist)
                        {
                            File.Delete(path);
                            exist = false;
                            save = 0;
                        }
                        if (hwb.StatusCode == HttpStatusCode.OK || hwb.StatusCode == HttpStatusCode.PartialContent)
                        {
                            long remain = hwb.ContentLength;
                            fileLength = save + remain;
                            using (var stream = hwb.GetResponseStream())
                            {
                                var mode = exist ? FileMode.Append : FileMode.Create;
                                using (var fs = new FileStream(path, mode, FileAccess.Write, FileShare.Read))
                                {
                                    var buf = new byte[64 * 1024];
                                    int l = 0;
                                    while (l < remain)
                                    {
                                        int _l = stream.Read(buf, 0, buf.Length);
                                        if (_l <= 0) break;
                                        fs.Write(buf, 0, _l);
                                        l += _l;
                                        downloadedLength = Math.Max(save + l, downloadedLength);
                                    }
                                }
                            }
                        }
                        hwr.Abort();
                    }
                }
                catch (WebException ex) when (ex.Status == WebExceptionStatus.Timeout)
                {
                    hwr.Abort();
                    result = null;
                    if (++retry > GameSetting.retryTime) return;
                    Request(null);
                }
                catch (Exception ex)
                {
                    hwr.Abort();
                }
            }
        }
        private void Finish()
        {
            Instance.count--;
            finish?.Invoke(url, result);
            Instance.CheckHttpQueue();
        }
        public void Update()
        {
            update?.Invoke(url, downloadedLength, fileLength);
        }
    }
}

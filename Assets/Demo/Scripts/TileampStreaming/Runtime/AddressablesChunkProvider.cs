using System;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace WorldStreaming
{
    /// <summary>持有一次资源加载请求的引用，使用完毕后由持有方调用 Dispose 释放。</summary>
    public interface IChunkLease<out T> : IDisposable where T : Object
    {
        /// <summary>请求已结束，成功与失败都算结束。</summary>
        bool IsDone { get; }
        /// <summary>仅在加载成功后返回资源。</summary>
        T Asset { get; }
        string Error { get; }
    }

    /// <summary>按资源地址发起加载，供流式调度器查询结果和释放引用。</summary>
    public interface IChunkAssetProvider
    {
        IChunkLease<T> Load<T>(string address) where T : Object;
    }

    public sealed class AddressablesChunkProvider : IChunkAssetProvider
    {
        public IChunkLease<T> Load<T>(string address) where T : Object =>
            new Lease<T>(Addressables.LoadAssetAsync<T>(address));

        sealed class Lease<T> : IChunkLease<T> where T : Object
        {
            AsyncOperationHandle<T> _handle;

            public Lease(AsyncOperationHandle<T> handle)
            {
                _handle = handle;
            }

            public bool IsDone => _handle.IsDone;
            public T Asset => _handle.Status == AsyncOperationStatus.Succeeded ? _handle.Result : null;
            public string Error => _handle.OperationException?.GetBaseException().Message;

            public void Dispose()
            {
                // 清除保存的句柄，避免重复释放同一次请求。
                if (_handle.IsValid())
                    Addressables.Release(_handle);
                _handle = default;
            }
        }
    }
}

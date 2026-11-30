using System.Data.Common;
using System.Globalization;
using System.IO;
using LinqCode.Abstractions.Collections;
using LinqCode.Abstractions.Connections;
using LinqCode.Arc.Services.Mvvm;
using LinqCode.Drivers.EFCore;
using LinqCode.Drivers.EFCore.Database;
using LinqCode.Runtime.Connections;

namespace LinqCode.Arc.Services.Connections;

public sealed partial class ArcConnectionService
{
    // 增删改：保存/改名/清口令/删除/清理失联项。每个改动都先落仓库再重建本地集合。
    /// <summary>保存（新增或更新）连接；密码只在密钥库可用时才会被接收。</summary>
    public async Task<ArcConnection> SaveAsync(
        ConnectionInfo connection,
        string? password = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        // 后面的集合修改要回到调用方（界面）线程：这里不能 ConfigureAwait(false)。
        await _repository.SaveAsync(connection, password, cancellationToken).ConfigureAwait(true);

        var stored = _repository.FindById(connection.Id) ?? connection;
        var existing = Find(connection.Id);
        if (existing is null)
        {
            existing = new ArcConnection(stored);
            Connections.Add(existing);
        }
        else
        {
            existing.Update(stored);
        }

        return existing;
    }

    /// <summary>改连接名（不碰连接串与密码引用），返回更新后的投影。</summary>
    /// <remarks>
    /// 走 <see cref="SaveAsync"/> 是为了让界面上的 <see cref="ArcConnection"/> 同步刷新名字；
    /// 直接改 <c>Info.Name</c> 只会让仓库与界面各说各话。
    /// </remarks>
    public async Task<ArcConnection> RenameAsync(
        ArcConnection connection,
        string name,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var copy = connection.Info.Clone();
        copy.Name = name.Trim();
        return await SaveAsync(copy, password: null, cancellationToken).ConfigureAwait(true);
    }

    /// <summary>清除连接保存的密码（保留连接本身），并同步界面投影的密码引用状态。</summary>
    public async Task ClearPasswordAsync(ArcConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await _repository.ClearPasswordAsync(connection.Id, cancellationToken).ConfigureAwait(true);
        if (_repository.FindById(connection.Id) is { } stored)
        {
            connection.Update(stored);
        }
    }

    public async Task DeleteAsync(ArcConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        // Connections 绑定在界面上，Remove 必须在调用方线程执行。
        await _repository.DeleteAsync(connection.Id, cancellationToken).ConfigureAwait(true);
        Connections.Remove(connection);
    }

    /// <summary>
    /// 移除失效连接，返回移除条数。两类目标：
    /// 数据源文件已经不存在的 SQLite 连接，以及离屏验收留下的临时库连接。
    /// </summary>
    /// <remarks>
    /// 这类记录的来源是离屏验收与临时库：库里早就删了，只剩连接定义指向空路径；
    /// 或者空库还在临时目录，但连接已经没有任何用处。用户看到的表现是
    /// 「连接树里一堆打不开的库」，逐条手删又太费事，所以给一个批量口。
    /// 只处理 SQLite——远端驱动的可达性本地判断不了，误删代价太大。
    /// </remarks>
    public async Task<int> PruneUnreachableAsync(CancellationToken cancellationToken = default)
    {
        var stale = Connections
            .Where(connection => connection.IsMissing || connection.IsVerificationArtifact)
            .ToArray();
        foreach (var connection in stale)
        {
            await _repository.DeleteAsync(connection.Id, cancellationToken).ConfigureAwait(true);
            Connections.Remove(connection);
        }

        return stale.Length;
    }
}

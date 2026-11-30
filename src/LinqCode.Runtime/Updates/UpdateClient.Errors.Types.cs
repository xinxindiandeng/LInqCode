using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using LinqCode.Abstractions.Net;
using LinqCode.Abstractions.Updates;
using LinqCode.Core.Updates;

namespace LinqCode.Runtime.Updates;

/// <summary>更新链路上自己产生的异常：<see cref="Exception.Message"/> 本身就是给用户看的中文。</summary>
internal sealed class UpdateException(string message) : Exception(message);

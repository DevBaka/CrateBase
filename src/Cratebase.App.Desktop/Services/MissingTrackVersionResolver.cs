using Cratebase.Core.Abstractions;
namespace Cratebase.App.Desktop.Services;
public sealed class MissingTrackVersionResolver(ILibraryQuery query,ILibraryRootRepository roots)
    :Cratebase.Server.MissingTrackVersionResolver(query,roots);
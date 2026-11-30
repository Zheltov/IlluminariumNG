using IlluminariumNG.Domain;

namespace IlluminariumNG.Application;

internal interface IRayVisibilityFactory
{
    IRayVisibility Create(Room room, IReadOnlyList<InteriorElement> elements,
        CancellationToken cancellation = default);
}

internal sealed class RayVisibilityException(string message, Exception? inner = null) : Exception(message, inner);

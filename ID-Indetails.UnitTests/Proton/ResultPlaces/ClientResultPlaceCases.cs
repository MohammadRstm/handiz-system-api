using ID_Indetails.api.DTO.Request.Clients;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>Clients: a new client shows in its business's clients list; a changed or archived one on its own page.</summary>
public sealed class ClientResultPlaceCases : IResultPlaceCases
{
    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_create_client", new CreateClientArgs(new CreateClientRequest { Name = "Acme" }),
            Done("client", 9, Client(9, "execution")), ProtonResultPlace.OnPage(ProtonPage.Clients, "execution", spot: ProtonSpot.ClientsList, rowId: 9)),
        new("propose_update_client", new UpdateClientArgs(9, new UpdateClientRequest(), new UpdateClientRequest()),
            Done("client", 9, Client(9)), ProtonResultPlace.Of(ProtonRefType.Client, 9)),
        new("propose_set_client_archived", new SetClientArchivedArgs(9, true),
            Done("client", 9, Client(9)), ProtonResultPlace.Of(ProtonRefType.Client, 9)),
    ];
}

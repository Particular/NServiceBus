#nullable enable

namespace NServiceBus;

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

class CompleteAction(
    IContainSagaData sagaData,
    Dictionary<string, SagaStorageFile> sagaFiles,
    SagaManifestCollection sagaManifests)
    : StorageAction(sagaData, sagaFiles, sagaManifests)
{
    public override Task Execute(CancellationToken cancellationToken = default)
    {
        var sagaFile = GetSagaFile();

        sagaFile.MarkAsCompleted();

        // The saga file is locked by this session until it is disposed, so nothing else can add timeouts in between.
        var timeoutsFilePath = sagaManifests.GetForEntityType(sagaData.GetType()).GetTimeoutsFilePath(sagaData.Id);
        if (File.Exists(timeoutsFilePath))
        {
            File.Delete(timeoutsFilePath);
        }

        return Task.CompletedTask;
    }
}
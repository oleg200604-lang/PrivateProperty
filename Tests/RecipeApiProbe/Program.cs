// Probe the exact reference assembly used for compilation, not a guessed game signature.
// Metadata only: neither runs the game nor loads proprietary implementation code.
using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

using var stream = File.OpenRead(args[0]);
using var pe = new PEReader(stream);
var m = pe.GetMetadataReader();
string Name(EntityHandle h) => h.Kind switch
{
    HandleKind.TypeDefinition => m.GetString(m.GetTypeDefinition((TypeDefinitionHandle)h).Name),
    HandleKind.TypeReference => m.GetString(m.GetTypeReference((TypeReferenceHandle)h).Name),
    _ => h.Kind.ToString()
};
foreach (var h in m.TypeDefinitions)
{
    var t = m.GetTypeDefinition(h);
    string name = m.GetString(t.Name);
    if (name == "Pawn")
        Console.WriteLine("Pawn declared interfaces: " + string.Join(", ",
            t.GetInterfaceImplementations().Select(i => Name(m.GetInterfaceImplementation(i).Interface))));
    if (name != "GenRecipe" && name != "Toils_Recipe" && name != "ThingMaker" &&
        name != "WorkGiver_GrowerHarvest" && name != "WorkGiver_GrowerSow" && name != "WorkGiver_Scanner" &&
        name != "WorkGiver_PlantsCut" && name != "WorkGiver_Miner" && name != "JobDriver" && name != "Pawn_JobTracker" &&
        name != "ThinkResult" && name != "ZoneManager" && name != "Thing" && name != "Pawn_PathFollower" &&
        name != "Bill" && name != "Bill_Production") continue;
    foreach (var mh in t.GetMethods())
    {
        var method = m.GetMethodDefinition(mh);
        string n = m.GetString(method.Name);
        if (n != "MakeRecipeProducts" && n != "PostProcessProduct" &&
            n != "FinishRecipeAndStartStoringProduct" && n != "MakeThing" &&
            n != "HasJobOnCell" && n != "JobOnCell" && n != "HasJobOnThing" && n != "JobOnThing" &&
            n != "EndJobWith" && n != "EndCurrentJob" && n != "get_Job" && n != "ZoneAt" &&
            n != "set_Position" && n != "TryEnterNextPathCell" && n != "StopDead" && n != "PawnAllowedToStartAnew" && n != "ShouldDoNow") continue;
        Console.WriteLine(name + "." + n + "(" + string.Join(", ", method.GetParameters()
            .Select(ph => m.GetParameter(ph)).Where(p => p.SequenceNumber != 0)
            .OrderBy(p => p.SequenceNumber).Select(p => m.GetString(p.Name))) + ")");
    }
}

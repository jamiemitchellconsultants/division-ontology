using System.Security.Cryptography;
using RuntimeKnowledge.Tests.Impact;

if (args is not [var output] || Directory.Exists(output) || File.Exists(output))
    throw new ArgumentException("Supply a new output directory for the reference fixture.");

var (manifest, blobs) = LargeModel.Bundle();
var snapshot = Convert.ToHexStringLower(SHA256.HashData(manifest));
var blobDirectory = Directory.CreateDirectory(Path.Combine(output, "blobs"));
var manifestDirectory = Directory.CreateDirectory(Path.Combine(output, "manifests"));
foreach (var (digest, bytes) in blobs)
    File.WriteAllBytes(Path.Combine(blobDirectory.FullName, digest), bytes);
File.WriteAllBytes(Path.Combine(manifestDirectory.FullName, snapshot + ".json"), manifest);
Console.WriteLine(snapshot);

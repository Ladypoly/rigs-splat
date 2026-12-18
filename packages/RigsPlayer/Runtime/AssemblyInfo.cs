using System.Runtime.CompilerServices;

[assembly:InternalsVisibleTo("RigsV6.Editor")]
[assembly:InternalsVisibleTo("RigsV6.Tests")]
[assembly:InternalsVisibleTo("RigsV6.Tests.Editor")]
#if RIGS_INTERNALS
// Set in the RigsUnity test app only. Its benchmarks replay older modes and read the page cache.
[assembly:InternalsVisibleTo("Assembly-CSharp")]
[assembly:InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

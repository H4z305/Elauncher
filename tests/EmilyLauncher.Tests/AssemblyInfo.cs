using Xunit;

// Several tests isolate Store/WuShield via EMILY_LAUNCHER_DATA process env var;
// disabling parallelization prevents concurrent tests from clobbering that override
// and touching the user's real %APPDATA% catalog.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// SPDX-License-Identifier: MIT

[assembly: CollectionBehavior(DisableTestParallelization = true)]
[assembly: TestCollectionOrderer(
    "Mocassin.App.Tests.TestSupport.HeadlessSessionStartupCollectionOrderer",
    "Mocassin.App.Tests")]

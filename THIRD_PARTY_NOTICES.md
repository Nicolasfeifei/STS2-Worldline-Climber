# Third-Party Notices

Last updated: 2026-12-21

## Random Foreseer

Combat Solver 的内置战斗模拟核心使用并改造了 Random Foreseer 的部分实现，现已获得原作者的许可。

Combat Solver's built-in combat simulation core uses and modifies portions of the Random Foreseer implementation with permission from its original author.

- Project: Random Foreseer
- Author and copyright holder: hotwords123
- GitHub: https://github.com/hotwords123/StS2.RandomForeseer
- Steam Workshop: https://steamcommunity.com/sharedfiles/filedetails/?id=3747531952

### Upstream License

Random Foreseer is published under the MIT License. Its copyright notice is retained in Combat Solver's root `LICENSE` file:

Copyright (c) 2026 hotwords123

### Permission Grant

On 2026-08-28, hotwords123 granted Combat Solver a non-exclusive, royalty-free, perpetual permission covering the Random Foreseer code for which hotwords123 owns the copyright. The permission allows Combat Solver to use, copy, modify, and redistribute that code, subject to all of the following conditions:

1. Retain attribution to hotwords123.
2. Retain a link to Random Foreseer.
3. Accurately describe the source relationship between Combat Solver and Random Foreseer.
4. Include a LICENSE or NOTICE file containing the above information with every binary distribution.

This file records that permission and is the NOTICE required by its conditions. It must be retained in source distributions and included with every Combat Solver binary distribution.

## Scope and Ownership

Random Foreseer code and the portions of Combat Solver derived from it remain subject to hotwords123's copyright and are distributed under the MIT License. Combat Solver's modifications, search system, deployment system, user interface, diagnostics, tests, documentation, and other original work are copyright Torch and their respective contributors and are also distributed under the MIT License.

Combat Solver does not load or distribute the Random Foreseer assembly as a runtime dependency. This runtime separation does not alter the source relationship described above.

At the time the permission above was granted, the Random Foreseer repository did not contain a public software license. Random Foreseer now publishes its repository under the MIT License. The earlier permission record remains here to preserve the attribution and source history under which the integration began.

## RunPilot community data

The optional RunPilot Wiki synchronization reads anonymous public metrics from Spire Codex (https://spire-codex.com/developers). It does not upload run, account, or player data. Spire Codex is developed by its respective contributors; extracted game data and game assets remain subject to Mega Crit's rights and the Codex API terms (https://github.com/ptrlrd/spire-codex/blob/main/API_TERMS.md). No Spire Codex source code is bundled in Combat Solver.

RitsuLib is a separate runtime dependency developed by OLC and distributed under the MIT License (https://github.com/BAKAOLC/STS2-RitsuLib). A combined archive that includes RitsuLib must also retain its own LICENSE file.

## SpireAdvisor and SpireNet

The optional NeuralBridge integration uses the unmodified SpireAdvisor mod and local inference service developed by YuuLuo (https://github.com/YuuLuo/spire-advisor), together with separately downloaded SpireNet checkpoints (https://github.com/YuuLuo/spirenet). The bridge does not copy SpireAdvisor source code or redistribute its checkpoints. SpireAdvisor is distributed under the MIT License; checkpoint terms and source notices should be reviewed from the upstream Releases before any redistribution.

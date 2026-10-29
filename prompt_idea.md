Lets build out a new plugin in this repo using my template JotunnTemplatePlugin.

The high level functions of this plugin will be as follows:
- A space, outside of the typical world area (massively above, below, right or left). Which will allow building.
- A way to teleport back to the main part of the world after dying.
- A way to reset/regenerate large portions of the map


For this first edition lets work on building a floating island either massively above or to the right/left of the world.

This floating islands would be generated as relatively small spaces only ~20 chunks of buildable space, with a buffer around them of water, flowing off the edge, similar to the main worldspace.

Each Island would be a singular biome, with full generation details for that biome.

Each island would get a monument in the center of the island that would be linked to its related boss stone. Interacting with the boss stone at the standing stones, after hanging the boss head for that boss would allow a player to teleport to that island.

The islands should be player specific, but a player could always travel to another players island by traveling through a normal portal.

The second part of this is building a system to change the world seed and regenerate the world (would need to re-link the standing stones once placed so players can teleport back to that.)
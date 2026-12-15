import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerSetProjectLocationTool(server: McpServer) {
  server.tool(
    "set_project_location",
    "Write shared coordinates and the elevation base of levels in the active document. sharedCoordinates sets the shared coordinates (millimeters, degrees) of the Project Base Point in the active project location, which is the value shown as E/W, N/S, Elevation and Angle to True North in the Project Location dialog; no element moves, only the relation between project and shared coordinates changes (the Survey Point, which is the shared origin, follows). levelBases sets the 'Elevation Base' (Project Base Point or Survey Point) of level types; level elevations in the model do not move. The change is risky, so without confirm=true the tool only returns a preview with the current and the planned values and changes nothing. Always run the preview first and apply on a copy of the model. If a level or a base point would move, the change is cancelled. Use get_project_location to read the current state.",
    {
      sharedCoordinates: z
        .object({
          eastWestMm: z.number().optional().describe("East/West of the Project Base Point in mm"),
          northSouthMm: z.number().optional().describe("North/South of the Project Base Point in mm"),
          elevationMm: z.number().optional().describe("Elevation of the Project Base Point in mm (the shared elevation)"),
          angleToTrueNorthDeg: z.number().optional().describe("Angle to True North in degrees"),
        })
        .optional()
        .describe("New shared coordinates of the Project Base Point, only the given values change"),
      levelBases: z
        .array(
          z.object({
            elementId: z.string().describe("ElementId of the level type, or of a level of that type"),
            elevationBase: z.enum(["Project Base Point", "Survey Point"]),
          })
        )
        .optional()
        .describe("Elevation base of level types; it applies to all levels of the type"),
      confirm: z
        .boolean()
        .optional()
        .describe("true applies the change, otherwise (default) only a preview is returned"),
    },
    async (args, extra) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("set_project_location", {
            sharedCoordinates: args.sharedCoordinates,
            levelBases: args.levelBases,
            confirm: args.confirm ?? false,
          });
        });

        return {
          content: [
            {
              type: "text",
              text: JSON.stringify(response, null, 2),
            },
          ],
        };
      } catch (error) {
        return {
          content: [
            {
              type: "text",
              text: `set project location failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

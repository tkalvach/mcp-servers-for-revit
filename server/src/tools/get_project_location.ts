import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerGetProjectLocationTool(server: McpServer) {
  server.tool(
    "get_project_location",
    "Read-only. Returns the active document title, the Project Base Point and Survey Point (internal and shared coordinates, elevation, angle to true north, parameters incl. clip state), the active project location and all project locations, all Revit links (path, status, name, offset, rotation) and, optionally, level elevations with their elevation base. All lengths in millimeters.",
    {
      includeLevels: z
        .boolean()
        .optional()
        .describe("Include levels with elevation base (default true)"),
    },
    async (args, extra) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("get_project_location", {
            includeLevels: args.includeLevels ?? true,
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
              text: `get project location failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

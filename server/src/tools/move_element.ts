import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerMoveElementTool(server: McpServer) {
  server.tool(
    "move_element",
    "Move one or more elements by an offset in millimeters along the model X, Y and Z axes. Hosted and joined elements follow Revit's usual behavior. Returns the bounding box of each element before and after the move.",
    {
      elementIds: z.array(z.string()).describe("The IDs of the elements to move"),
      x: z.number().optional().describe("Offset along the X axis in mm"),
      y: z.number().optional().describe("Offset along the Y axis in mm"),
      z: z.number().optional().describe("Offset along the Z axis in mm"),
    },
    async (args, extra) => {
      const params = {
        elementIds: args.elementIds,
        x: args.x ?? 0,
        y: args.y ?? 0,
        z: args.z ?? 0,
      };

      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("move_element", params);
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
              text: `move element failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

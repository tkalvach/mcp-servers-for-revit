import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerFlipInstanceTool(server: McpServer) {
  server.tool(
    "flip_instance",
    "Flip family instances such as doors and windows with Revit's own flip controls. flipHand swaps the hinge side, flipFacing swaps the side the door opens to. Never mirrors the element. Returns parameters and flip state before and after.",
    {
      elementIds: z.array(z.string()).describe("The IDs of the family instances"),
      flipHand: z.boolean().optional().describe("Flip the hand (hinge side)"),
      flipFacing: z.boolean().optional().describe("Flip the facing (opening side)"),
    },
    async (args, extra) => {
      const params = {
        elementIds: args.elementIds,
        flipHand: args.flipHand ?? false,
        flipFacing: args.flipFacing ?? false,
      };

      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("flip_instance", params);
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
              text: `flip instance failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

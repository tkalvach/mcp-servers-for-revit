import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerGetElementInfoTool(server: McpServer) {
  server.tool(
    "get_element_info",
    "Read all instance and type parameters of elements by ID, including custom and shared parameters. For family instances (doors, windows) also returns the hand/facing flip state, whether it is mirrored, and the rooms on both sides.",
    {
      elementIds: z.array(z.string()).describe("The IDs of the elements to read"),
    },
    async (args, extra) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("get_element_info", {
            elementIds: args.elementIds,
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
              text: `get element info failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

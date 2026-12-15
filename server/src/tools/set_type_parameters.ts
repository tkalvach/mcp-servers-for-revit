import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerSetTypeParametersTool(server: McpServer) {
  server.tool(
    "set_type_parameters",
    "Write type parameters (not instance parameters) in the active document. Each change names a type by ElementId (the ID of an instance is accepted and resolved to its type) and gives parameter names with new values. Besides the localized parameter names, the aliases typeMark, description, typeComments and url work in any Revit language. Numeric parameters are given as text in the document's display units, for example '2100'. All or nothing: nothing changes if any name, type or value is refused. Returns the values before and after.",
    {
      changes: z
        .array(
          z.object({
            elementId: z.string().describe("ElementId of the type, or of an instance of it"),
            parameters: z
              .record(z.string())
              .describe("Parameter name to new value, for example {\"typeMark\": \"O1\", \"description\": \"Okno 900x1500\"}"),
          })
        )
        .describe("The types and their new parameter values"),
    },
    async (args, extra) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("set_type_parameters", {
            changes: args.changes,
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
              text: `set type parameters failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

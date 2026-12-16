import { z } from "zod";
import { McpServer } from "@modelcontextprotocol/sdk/server/mcp.js";
import { withRevitConnection } from "../utils/ConnectionManager.js";

export function registerExportSheetsPdfTool(server: McpServer) {
  server.tool(
    "export_sheets_pdf",
    "Export sheets to PDF files (Revit 2020 has no PDF export). Each sheet is printed to a Windows printer that writes PostScript into a file port (default printer 'MCP PDF') and converted with Ghostscript (shipped with PDF24). The paper is chosen from the size of the title block of the sheet, so the PDF page has exactly the format of the sheet; a missing custom paper (Windows form named PS_widthxheight in mm) is reported. Sheets are given by sheetNumbers and/or sheetIds, without them the active sheet is exported. The model is not changed, but the print manager is used temporarily and restored; a virtual printer may open a dialog that blocks Revit, so run it first on a copy of the model. Without confirm=true the tool only returns the plan (sheets, paper, file names, problems) and prints nothing. The tool stops after about 90 seconds and returns remainingSheetNumbers, call it again with them. Existing files are skipped unless overwrite=true. File names follow fileNameTemplate with {number} and {name}, spaces become hyphens.",
    {
      folder: z.string().describe("Absolute path of the target folder, created when missing"),
      sheetNumbers: z.array(z.string()).optional().describe("Sheet numbers to export"),
      sheetIds: z.array(z.string()).optional().describe("ElementIds of sheets to export"),
      fileNameTemplate: z.string().optional().describe("File name without extension, default '{number}-{name}'"),
      overwrite: z.boolean().optional().describe("Replace existing files (default false)"),
      printer: z.string().optional().describe("Windows printer that writes PostScript to a file port (default 'MCP PDF')"),
      ghostscriptPath: z.string().optional().describe("Path to gswin64c.exe, default the one of PDF24"),
      confirm: z.boolean().optional().describe("Print for real; without it only the plan is returned"),
    },
    async (args, extra) => {
      try {
        const response = await withRevitConnection(async (revitClient) => {
          return await revitClient.sendCommand("export_sheets_pdf", args);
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
              text: `export sheets pdf failed: ${
                error instanceof Error ? error.message : String(error)
              }`,
            },
          ],
        };
      }
    }
  );
}

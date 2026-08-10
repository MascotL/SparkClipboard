import { inject } from "vue";

export const SIDEBAR_WIDTH = "16rem";
export const SIDEBAR_WIDTH_MOBILE = "18rem";
export const SIDEBAR_WIDTH_ICON = "3rem";
export const SIDEBAR_KEYBOARD_SHORTCUT = "b";

export const SIDEBAR_CONTEXT = Symbol("SIDEBAR_CONTEXT");

export function useSidebar() {
  const context = inject(SIDEBAR_CONTEXT, null);

  if (!context) {
    throw new Error("useSidebar must be used within a SidebarProvider.");
  }

  return context;
}

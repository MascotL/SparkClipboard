<template>
  <WindowFrame
    @minimize="handleWindowCommand('minimize')"
    @close="handleWindowCommand('close')"
  >
    <SidebarProvider storage-key="spark-main-sidebar" class="main-menu-sidebar-provider">
      <Sidebar collapsible="none" class="main-menu-sidebar">
        <SidebarHeader class="main-menu-sidebar-header" aria-label="拖拽窗口">
          <div class="main-menu-brand" aria-label="Spark Clipboard">
            <img class="main-menu-brand-icon" :src="applicationIcon" alt="" />
            <span class="main-menu-brand-copy">
              <span class="main-menu-brand-name">Spark Clipboard</span>
              <span class="main-menu-brand-version">v0.0.1</span>
            </span>
          </div>
          <div class="main-menu-sidebar-drag-region" data-tauri-drag-region aria-hidden="true" />
        </SidebarHeader>

        <SidebarContent>
          <SidebarGroup v-for="group in menuGroups" :key="group.label">
            <SidebarGroupLabel>{{ group.label }}</SidebarGroupLabel>
            <SidebarGroupContent>
              <SidebarMenu>
                <SidebarMenuItem v-for="item in group.items" :key="item.id">
                  <SidebarMenuButton as-child :is-active="activePage === item.id">
                    <a href="#" @click.prevent="activePage = item.id">
                      <Icon :icon="item.icon" />
                      <span>{{ item.label }}</span>
                    </a>
                  </SidebarMenuButton>
                </SidebarMenuItem>
              </SidebarMenu>
            </SidebarGroupContent>
          </SidebarGroup>
        </SidebarContent>
      </Sidebar>

      <SidebarInset class="main-menu-content">
        <MainMenuPage :title="activePageTitle">
          <component :is="activePageComponent" v-bind="activePageProps" />
        </MainMenuPage>
      </SidebarInset>
    </SidebarProvider>
  </WindowFrame>
</template>

<script setup>
import { computed, onMounted, onUnmounted, ref } from "vue";
import { Icon } from "@iconify/vue";
import { desktopCommunication } from "@/communication/desktop";
import {
  Sidebar,
  SidebarContent,
  SidebarGroup,
  SidebarGroupContent,
  SidebarGroupLabel,
  SidebarHeader,
  SidebarInset,
  SidebarMenu,
  SidebarMenuButton,
  SidebarMenuItem,
  SidebarProvider,
} from "@/components/ui/sidebar";
import WindowFrame from "@/components/window/WindowFrame.vue";
import MainMenuPage from "./components/MainMenuPage.vue";
import SettingsPageRenderer from "./components/SettingsPageRenderer.vue";
import { settingsMenuGroups, settingsPages } from "./settings/registry.js";
import applicationIcon from "../../../src-tauri/icons/128x128.png";

const activePage = ref("general");

const menuGroups = settingsMenuGroups;

const activePageDefinition = computed(() => (
  settingsPages.find((page) => page.id === activePage.value) ?? settingsPages[0]
));

const activePageTitle = computed(() => (
  activePageDefinition.value?.title ?? ""
));

const activePageComponent = computed(() => (
  activePageDefinition.value?.kind === 'schema'
    ? SettingsPageRenderer
    : activePageDefinition.value?.component
));

const activePageProps = computed(() => (
  activePageDefinition.value?.kind === 'schema'
    ? { page: activePageDefinition.value }
    : activePageDefinition.value?.pageProps ?? {}
));

const handleWindowCommand = async (command) => {
  try {
    if (command === "minimize") await desktopCommunication.window.minimizeCurrent();
    if (command === "close") await desktopCommunication.window.hideCurrentNative();
    return;
  } catch {
    // Fall back to the legacy WebView2 host during standalone frontend preview.
  }

  const payload = {
    action: "main-menu:window-command",
    command
  };

  window.chrome?.webview?.postMessage?.(payload);
  window.webkit?.messageHandlers?.sparkClipboard?.postMessage?.(payload);
  window.dispatchEvent(new CustomEvent("sparkclipboard:main-menu-window-command", { detail: payload }));
};

onMounted(() => {
  document.documentElement.classList.add("main-menu-page");
  document.body.classList.add("main-menu-page");
});

onUnmounted(() => {
  document.documentElement.classList.remove("main-menu-page");
  document.body.classList.remove("main-menu-page");
});
</script>

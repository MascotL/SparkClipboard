<template>
  <div class="all-data-page">
    <div class="all-data-toolbar">
      <DateRangePicker v-model="dateRange" />

      <Button variant="outline" size="icon-sm" class="all-data-refresh-button" type="button" aria-label="刷新">
        <Icon :icon="refreshLine" />
      </Button>
    </div>

    <div class="all-data-table-shell">
      <Table>
        <TableHeader>
          <TableRow>
            <TableHead>类型</TableHead>
            <TableHead>内容</TableHead>
            <TableHead>来源</TableHead>
            <TableHead class="text-right">时间</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          <TableRow v-for="item in rows" :key="item.id">
            <TableCell>{{ item.type }}</TableCell>
            <TableCell class="max-w-[260px] truncate">{{ item.content }}</TableCell>
            <TableCell>{{ item.source }}</TableCell>
            <TableCell class="text-right text-muted-foreground">{{ item.time }}</TableCell>
          </TableRow>
        </TableBody>
      </Table>
    </div>

    <div class="all-data-footer">
      <div class="all-data-page-size">
        <span>每页</span>
        <Select v-model="pageSize">
          <SelectTrigger class="all-data-page-size-trigger">
            <SelectValue />
          </SelectTrigger>
          <SelectContent class="all-data-page-size-content">
            <SelectItem v-for="size in pageSizes" :key="size" :value="size">
              {{ size }} 条
            </SelectItem>
          </SelectContent>
        </Select>
      </div>

      <Pagination
        v-model:page="currentPage"
        class="all-data-pagination"
        :items-per-page="pageSize"
        :total="42"
        :sibling-count="1"
        show-edges
      >
        <PaginationContent v-slot="{ items }">
          <PaginationPrevious size="sm" class="all-data-page-nav">
            上一页
          </PaginationPrevious>
          <template v-for="item in items" :key="`${item.type}-${item.value}`">
            <PaginationItem
              v-if="item.type === 'page'"
              :value="item.value"
              :is-active="item.value === currentPage"
              size="sm"
            >
              {{ item.value }}
            </PaginationItem>
            <PaginationEllipsis v-else />
          </template>
          <PaginationNext size="sm" class="all-data-page-nav">
            下一页
          </PaginationNext>
        </PaginationContent>
      </Pagination>
    </div>
  </div>
</template>

<script setup>
import { ref } from "vue";
import { Icon } from "@iconify/vue";
import { CalendarDate } from "@internationalized/date";
import { Button } from "@/components/ui/button";
import { DateRangePicker } from "@/components/ui/date-picker";
import {
  Pagination,
  PaginationContent,
  PaginationEllipsis,
  PaginationItem,
  PaginationNext,
  PaginationPrevious,
} from "@/components/ui/pagination";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/components/ui/select";
import {
  Table,
  TableBody,
  TableCell,
  TableHead,
  TableHeader,
  TableRow,
} from "@/components/ui/table";
import refreshLine from "@iconify-icons/mingcute/refresh-2-line";

const currentPage = ref(1);
const pageSize = ref(10);
const pageSizes = [10, 20, 50, 100];
const dateRange = ref({
  start: new CalendarDate(2026, 6, 20),
  end: new CalendarDate(2026, 6, 26),
});

const rows = [
  { id: 1, type: "文本", content: "会议纪要：确认新版剪切板窗口交互细节", source: "Chrome", time: "刚刚" },
  { id: 2, type: "HTML", content: "<section class=\"toolbar\">...</section>", source: "VS Code", time: "8 分钟前" },
  { id: 3, type: "图片", content: "screenshot-2026-06-26.png", source: "截图工具", time: "36 分钟前" },
  { id: 4, type: "文件", content: "C:\\Users\\28024\\Desktop\\demo.docx", source: "资源管理器", time: "昨天" },
  { id: 5, type: "目录", content: "C:\\Users\\28024\\Desktop\\workspace", source: "资源管理器", time: "6月24日" },
];
</script>

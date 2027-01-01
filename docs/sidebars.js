const sidebars = {
  docsSidebar: [
    "index",
    {
      type: "category",
      label: "Getting started",
      items: [
        "getting-started/installation",
        "getting-started/first-job",
      ],
    },
    {
      type: "category",
      label: "Concepts",
      items: [
        "concepts/jobs-and-steps",
        "concepts/chunk-processing",
        "concepts/restartability",
        "concepts/parameters-and-context",
      ],
    },
    {
      type: "category",
      label: "Guides",
      items: [
        "guides/persistence",
        "guides/retry-and-skip",
        "guides/telemetry",
        "guides/dashboard",
        "guides/samples",
        "guides/aspire",
        "guides/file-formats",
        "guides/mapping-attributes",
        "guides/testing",
      ],
    },
    {
      type: "category",
      label: "Reference",
      items: [
        "reference/packages",
        "reference/architecture",
        "reference/troubleshooting",
      ],
    },
  ],
};

module.exports = sidebars;

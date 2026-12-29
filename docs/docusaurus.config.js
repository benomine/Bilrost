const repository = process.env.GITHUB_REPOSITORY;
const [owner, project] = repository?.split("/") ?? [];
const isUserOrOrganizationSite = project === `${owner}.github.io`;

/** @type {import('@docusaurus/types').Config} */
const config = {
  title: "Bifrost",
  tagline: "Restartable, chunk-oriented batch processing for .NET",
  favicon: "img/bifrost-icon.png",
  url: owner ? `https://${owner}.github.io` : "https://github.com",
  baseUrl: isUserOrOrganizationSite ? "/" : project ? `/${project}/` : "/",
  onBrokenLinks: "throw",
  markdown: {
    hooks: {
      onBrokenMarkdownLinks: "throw",
    },
  },
  presets: [
    [
      "classic",
      {
        docs: {
          path: "content",
          routeBasePath: "docs",
          sidebarPath: "./sidebars.js",
        },
        blog: false,
        theme: {
          customCss: "./src/css/custom.css",
        },
      },
    ],
  ],
  themeConfig: {
    colorMode: {
      respectPrefersColorScheme: true,
    },
    navbar: {
      logo: {
        alt: "Bifrost logo",
        src: "img/bifrost-logo.png",
      },
      title: "Bifrost",
      items: [
        {
          to: "/docs",
          label: "Documentation",
          position: "left",
        },
        ...(repository
          ? [
              {
                href: `https://github.com/${repository}`,
                label: "GitHub",
                position: "right",
              },
            ]
          : []),
      ],
    },
    footer: {
      style: "dark",
      links: [
        {
          title: "Documentation",
          items: [
            {
              label: "Getting started",
              to: "/docs/getting-started/installation",
            },
            {
              label: "Concepts",
              to: "/docs/concepts/jobs-and-steps",
            },
            {
              label: "Package reference",
              to: "/docs/reference/packages",
            },
          ],
        },
      ],
      copyright: `Copyright ${new Date().getFullYear()} Bifrost contributors.`,
    },
    prism: {
      additionalLanguages: ["csharp", "powershell", "bash", "json"],
    },
  },
};

module.exports = config;

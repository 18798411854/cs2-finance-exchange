const path = require("path");

/**
 * Screenshot bundle for the MAIN exchange UI (same real components + same
 * css-loader hashing as the game build). Separate from panel-measure so that
 * its index.html / build folder stays untouched.
 */

const NODE_MODULES = path.resolve(__dirname, "..", "..", "node_modules");
const UI_SRC = path.resolve(__dirname, "..", "..", "src");

const MiniCssExtractPlugin = require(path.join(NODE_MODULES, "mini-css-extract-plugin"));

module.exports = {
  mode: "development",
  devtool: false,
  stats: "errors-warnings",
  entry: {
    shot: path.join(__dirname, "shot.tsx"),
  },
  output: {
    path: path.join(__dirname, "build"),
    filename: "[name].js",
    clean: true,
  },
  module: {
    rules: [
      {
        test: /\.tsx?$/,
        use: {
          loader: "ts-loader",
          options: {
            configFile: path.join(__dirname, "tsconfig.json"),
            transpileOnly: true,
          },
        },
        exclude: /node_modules/,
      },
      {
        test: /\.s?css$/,
        include: UI_SRC,
        use: [
          MiniCssExtractPlugin.loader,
          {
            loader: "css-loader",
            options: {
              url: true,
              importLoaders: 1,
              modules: {
                exportLocalsConvention: "camelCase",
                localIdentName: "[local]_[hash:base64:3]",
              },
            },
          },
        ],
      },
    ],
  },
  resolve: {
    extensions: [".tsx", ".ts", ".js"],
    modules: [NODE_MODULES, UI_SRC, "node_modules"],
    alias: {
      "cs2/api": path.join(__dirname, "..", "panel-measure", "cs2-api-stub.tsx"),
      "cs2/l10n": path.join(__dirname, "..", "panel-measure", "cs2-l10n-stub.ts"),
      "cs2/ui": path.join(__dirname, "..", "panel-measure", "cs2-ui-stub.tsx"),
    },
  },
  resolveLoader: {
    modules: [NODE_MODULES, "node_modules"],
  },
  plugins: [new MiniCssExtractPlugin({ filename: "[name].css" })],
};

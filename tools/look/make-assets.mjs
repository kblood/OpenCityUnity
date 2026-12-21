#!/usr/bin/env node
// U2 look assets: writes the look Shader Graphs, their materials and every .meta the look needs, all deterministic, so a
// rerun changes nothing and no GUID depends on which editor imported the file first.
//
//   node tools/look/make-assets.mjs            write (or rewrite) the generated files
//   node tools/look/make-assets.mjs --check    exit 1 if a generated file is missing or differs (CI, pre-commit)
//
// Shader Graphs: each is one Custom Function node (Assets/OpenCity/Look/Shaders/OpenCityLook.hlsl) fed by the mesh
// streams the kit writes (UV0..UV3, vertex colour) and the world position / normal / tangent / view direction, wired to
// the URP Lit (or Decal) blocks. Edit the HLSL for the look; edit this file only to change what a graph is wired to.
// GUIDs: md5("opencity-unity:" + repo path) of the asset the .meta belongs to. Shader Graph object ids: md5 of graph + node.
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { KIT_GRAPHS } from '../check-materials.mjs';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const LOOK = 'Assets/OpenCity/Look';
const RES = `${LOOK}/Resources/OpenCityLook`;
const check = process.argv.includes('--check');
const problems = [];
const written = [];

const KIT_GRAPHS_BY_NAME = Object.fromEntries(Object.entries(KIT_GRAPHS).map(([guid, g]) => [g.path.split('/').pop().replace('.shadergraph', ''), guid]));
export const md5 = s => createHash('md5').update(s).digest('hex');
export const guidOf = repoPath => md5(`opencity-unity:${repoPath}`);

function emit(repoPath, text) {
  const file = join(ROOT, repoPath);
  const old = existsSync(file) ? readFileSync(file, 'utf8') : null;
  if (old === text) return;
  if (check) { problems.push(`${repoPath}: ${old === null ? 'missing' : 'differs from the generator'}`); return; }
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, text);
  written.push(repoPath);
}

// ---- .meta files ----------------------------------------------------------------------------------------------------
const folderMeta = p => `fileFormatVersion: 2\nguid: ${guidOf(p)}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
const simpleMeta = (p, importer, extra = '') => `fileFormatVersion: 2\nguid: ${guidOf(p)}\n${importer}:\n${extra}  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
const scriptMeta = p => `fileFormatVersion: 2\nguid: ${guidOf(p)}\nMonoImporter:\n  externalObjects: {}\n  serializedVersion: 2\n  defaultReferences: []\n  executionOrder: 0\n  icon: {instanceID: 0}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
const shaderGraphMeta = p => `fileFormatVersion: 2\nguid: ${guidOf(p)}\nScriptedImporter:\n  internalIDToNameTable: []\n  externalObjects: {}\n  serializedVersion: 2\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n  script: {fileID: 11500000, guid: 625f186215c104763be7675aa2d941aa, type: 3}\n`;

/** Texture2DArray from a vertical strip: `rows` slices, top row first. */
function arrayTextureMeta(p, { rows, srgb, wrap = 0, maxSize = 8192, coverage = false, shape = 4, aniso = null }) {
  const platform = target => `  - serializedVersion: 3
    buildTarget: ${target}
    maxTextureSize: ${maxSize}
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 2
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
`;
  return `fileFormatVersion: 2
guid: ${guidOf(p)}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 12
  mipmaps:
    mipMapMode: 0
    enableMipMap: 1
    sRGBTexture: ${srgb ? 1 : 0}
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: ${coverage ? 1 : 0}
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: ${maxSize}
  textureSettings:
    serializedVersion: 2
    filterMode: 2
    aniso: ${aniso ?? (wrap === 0 ? 8 : 2)}
    mipBias: 0
    wrapU: ${wrap}
    wrapV: ${wrap}
    wrapW: ${wrap}
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: 0
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {x: 0.5, y: 0.5}
  spritePixelsToUnits: 100
  spriteBorder: {x: 0, y: 0, z: 0, w: 0}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: ${coverage ? 1 : 0}
  alphaIsTransparency: 0
  spriteTessellationDetail: -1
  textureType: 0
  textureShape: ${shape}
  singleChannelComponent: 0
  flipbookRows: ${rows}
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
${platform('DefaultTexturePlatform')}${platform('Standalone')}  spriteSheet:
    serializedVersion: 2
    sprites: []
    outline: []
    physicsShape: []
    bones: []
    spriteID:
    internalID: 0
    vertices: []
    indices:
    edges: []
    weights: []
    secondaryTextures: []
    nameFileIdTable: {}
  mipmapLimitGroupName:
  pSDRemoveMatte: 0
  userData:
  assetBundleName:
  assetBundleVariant:
`;
}

// ---- Shader Graph JSON ------------------------------------------------------------------------------------------------
function shaderGraph(name, spec) {
  const docs = [];
  const id = key => md5(`${name}:${key}`);
  const rect = (x, y, w = 200, h = 150) => ({ m_Expanded: true, m_Position: { serializedVersion: '2', x, y, width: w, height: h } });
  const nodeBase = (type, key, label, x, y, sgVersion = 0, extra = {}) => ({
    m_SGVersion: sgVersion, m_Type: `UnityEditor.ShaderGraph.${type}`, m_ObjectId: id(key), m_Group: { m_Id: '' }, m_Name: label,
    m_DrawState: rect(x, y), m_Slots: [], synonyms: [], m_Precision: 0, m_PreviewExpanded: false, m_DismissedVersion: 0, m_PreviewMode: 0,
    m_CustomColors: { m_SerializableColors: [] }, ...extra,
  });
  const vec = n => n === 1 ? 0 : n === 2 ? { x: 0, y: 0 } : n === 3 ? { x: 0, y: 0, z: 0 } : { x: 0, y: 0, z: 0, w: 0 };
  const slotType = n => ({ 1: 'Vector1MaterialSlot', 2: 'Vector2MaterialSlot', 3: 'Vector3MaterialSlot', 4: 'Vector4MaterialSlot' })[n];
  function slot(key, slotId, display, output, n, stage = 3, shaderName = display) {
    const s = { m_SGVersion: 0, m_Type: `UnityEditor.ShaderGraph.${slotType(n)}`, m_ObjectId: id(key), m_Id: slotId, m_DisplayName: display,
      m_SlotType: output ? 1 : 0, m_Hidden: false, m_ShaderOutputName: shaderName, m_StageCapability: stage, m_Value: vec(n), m_DefaultValue: vec(n), m_Labels: [] };
    docs.push(s);
    return { m_Id: s.m_ObjectId };
  }
  const nodes = [], edges = [], properties = [];
  const edge = (fromNode, fromSlot, toNode, toSlot) => edges.push({ m_OutputSlot: { m_Node: { m_Id: fromNode }, m_SlotId: fromSlot }, m_InputSlot: { m_Node: { m_Id: toNode }, m_SlotId: toSlot } });

  // Inputs.
  const sources = {};
  const input = (key, i) => {
    if (sources[key]) return sources[key];
    const x = -1400, y = -400 + i * 140;
    let node;
    if (/^uv[0-3]$/.test(key)) {
      node = nodeBase('UVNode', key, 'UV', x, y, 0, { m_OutputChannel: Number(key[2]) });
      node.synonyms = ['texcoords', 'coords', 'coordinates'];
      node.m_Slots.push(slot(`${key}.out`, 0, 'Out', true, 4, 3, 'Out'));
    } else if (key === 'color') {
      node = nodeBase('VertexColorNode', key, 'Vertex Color', x, y, 0, { m_PreviewMode: 2 });
      node.m_Slots.push(slot(`${key}.out`, 0, 'Out', true, 4, 3, 'Out'));
    } else if (key === 'pos' || key === 'posOS') {
      node = nodeBase('PositionNode', key, 'Position', x, y, 1, { m_PreviewMode: 2, m_Space: key === 'pos' ? 4 : 0, m_PositionSource: 0 });
      node.synonyms = ['location'];
      node.m_Precision = 1;
      node.m_Slots.push(slot(`${key}.out`, 0, 'Out', true, 3, 3, 'Out'));
    } else if (key === 'normal' || key === 'tangent') {
      node = nodeBase(key === 'normal' ? 'NormalVectorNode' : 'TangentVectorNode', key, key === 'normal' ? 'Normal Vector' : 'Tangent Vector', x, y, 0, { m_PreviewMode: 2, m_Space: 2 });
      node.m_Slots.push(slot(`${key}.out`, 0, 'Out', true, 3, 3, 'Out'));
    } else if (key === 'view') {
      node = nodeBase('ViewDirectionNode', key, 'View Direction', x, y, 1, { m_PreviewMode: 2, m_Space: 2 });
      node.m_Slots.push(slot(`${key}.out`, 0, 'Out', true, 3, 3, 'Out'));
    } else if (/^(prop|vec|tex):/.test(key)) {
      // A material property: prop: a colour (white), vec: a vector (raw values, no colour conversion: Material.SetVector),
      // tex: a 2D texture with its tiling and offset (default flat normal map).
      const kind = key.slice(0, 3), ref = key.slice(key.indexOf(':') + 1);
      const common = { m_ObjectId: id(`property.${ref}`),
        m_Guid: { m_GuidSerialized: id(`guid.${ref}`).replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5') }, m_Name: ref.replace(/^_/, ''),
        m_DefaultRefNameVersion: 1, m_RefNameGeneratedByDisplayName: ref.replace(/^_/, ''), m_DefaultReferenceName: ref, m_OverrideReferenceName: '',
        m_GeneratePropertyBlock: true, m_UseCustomSlotLabel: false, m_CustomSlotLabel: '', m_DismissedVersion: 0, m_Precision: 0,
        overrideHLSLDeclaration: false, hlslDeclarationOverride: 0, m_Hidden: false };
      const prop = kind === 'tex'
        ? { m_SGVersion: 0, m_Type: 'UnityEditor.ShaderGraph.Internal.Texture2DShaderProperty', ...common,
          m_Value: { m_SerializedTexture: '{"texture":{"instanceID":0}}', m_Guid: '' }, isMainTexture: false, useTilingAndOffset: true,
          m_Modifiable: true, m_DefaultType: 3 }
        : kind === 'vec'
          ? { m_SGVersion: 1, m_Type: 'UnityEditor.ShaderGraph.Internal.Vector4ShaderProperty', ...common, m_Value: { x: 0, y: 0, z: 0, w: 0 } }
          : { m_SGVersion: 3, m_Type: 'UnityEditor.ShaderGraph.Internal.ColorShaderProperty', ...common, m_PerRendererData: false, m_customAttributes: [],
            m_Value: { r: 1, g: 1, b: 1, a: 1 }, isMainColor: false, m_ColorMode: 0 };
      properties.push(prop);
      node = nodeBase('PropertyNode', key, 'Property', x, y, 0, { m_Property: { m_Id: prop.m_ObjectId } });
      node.m_PreviewExpanded = true;
      if (kind === 'tex') {
        const out = { m_SGVersion: 0, m_Type: 'UnityEditor.ShaderGraph.Texture2DMaterialSlot', m_ObjectId: id(`${key}.out`), m_Id: 0,
          m_DisplayName: ref.replace(/^_/, ''), m_SlotType: 1, m_Hidden: false, m_ShaderOutputName: 'Out', m_StageCapability: 3, m_BareResource: false };
        docs.push(out);
        node.m_Slots.push({ m_Id: out.m_ObjectId });
      } else node.m_Slots.push(slot(`${key}.out`, 0, ref.replace(/^_/, ''), true, 4, 3, 'Out'));
    } else throw new Error(`unknown input ${key}`);
    docs.push(node);
    nodes.push(node.m_ObjectId);
    sources[key] = node.m_ObjectId;
    return node.m_ObjectId;
  }

  // The Custom Function node: inputs first (slot ids 0..), then outputs.
  const fn = nodeBase('CustomFunctionNode', 'fn', `${spec.fn} (Custom Function)`, -700, -200, 1,
    { m_SourceType: 0, m_FunctionName: spec.fn, m_FunctionSource: guidOf(`${LOOK}/Shaders/${spec.source ?? 'OpenCityLook.hlsl'}`), m_FunctionBody: '' });
  fn.synonyms = ['code', 'HLSL'];
  const dims = { uv0: 4, uv1: 4, uv2: 4, uv3: 4, color: 4, pos: 3, posOS: 3, normal: 3, tangent: 3, view: 3 };
  spec.inputs.forEach(([param, source], i) => {
    if (source.startsWith('tex:')) {
      const t = { m_SGVersion: 0, m_Type: 'UnityEditor.ShaderGraph.Texture2DInputMaterialSlot', m_ObjectId: id(`fn.in.${param}`), m_Id: i,
        m_DisplayName: param, m_SlotType: 0, m_Hidden: false, m_ShaderOutputName: param, m_StageCapability: 3, m_BareResource: false,
        m_Texture: { m_SerializedTexture: '{"texture":{"instanceID":0}}', m_Guid: '' }, m_DefaultType: 3 };
      docs.push(t);
      fn.m_Slots.push({ m_Id: t.m_ObjectId });
    } else fn.m_Slots.push(slot(`fn.in.${param}`, i, param, false, /^(prop|vec):/.test(source) ? 4 : dims[source]));
    edge(input(source, i), 0, fn.m_ObjectId, i);
  });
  const outBase = spec.inputs.length;
  spec.outputs.forEach(([param, n], i) => fn.m_Slots.push(slot(`fn.out.${param}`, outBase + i, param, true, n)));
  docs.push(fn);
  nodes.push(fn.m_ObjectId);
  // An optional vertex stage function (the far lights' camera-facing quads): its one output, an object-space position, goes
  // to the vertex Position block.
  let vfn = null;
  if (spec.vertex) {
    vfn = nodeBase('CustomFunctionNode', 'vfn', `${spec.vertex.fn} (Custom Function)`, -700, -600, 1,
      { m_SourceType: 0, m_FunctionName: spec.vertex.fn, m_FunctionSource: guidOf(`${LOOK}/Shaders/OpenCityLook.hlsl`), m_FunctionBody: '' });
    vfn.synonyms = ['code', 'HLSL'];
    spec.vertex.inputs.forEach(([param, source], i) => {
      vfn.m_Slots.push(slot(`vfn.in.${param}`, i, param, false, dims[source], 1));
      edge(input(source, i), 0, vfn.m_ObjectId, i);
    });
    vfn.m_Slots.push(slot('vfn.out.Position', spec.vertex.inputs.length, 'Position', true, 3, 1));
    docs.push(vfn);
    nodes.push(vfn.m_ObjectId);
  }

  // Blocks.
  const blockSlot = (key, desc) => {
    const base = { m_SGVersion: 0, m_ObjectId: id(`block.${key}.slot`), m_Id: 0, m_Hidden: false, m_Labels: [] };
    switch (desc) {
      case 'Position': case 'Normal': case 'Tangent':
        return { ...base, m_Type: `UnityEditor.ShaderGraph.${desc === 'Normal' ? 'Normal' : desc}MaterialSlot`, m_DisplayName: desc, m_SlotType: 0,
          m_ShaderOutputName: desc, m_StageCapability: 1, m_Value: vec(3), m_DefaultValue: vec(3), m_Space: 0 };
      case 'BaseColor': return { ...base, m_Type: 'UnityEditor.ShaderGraph.ColorRGBMaterialSlot', m_DisplayName: 'Base Color', m_SlotType: 0, m_ShaderOutputName: 'BaseColor',
        m_StageCapability: 2, m_Value: { x: 0.5, y: 0.5, z: 0.5 }, m_DefaultValue: vec(3), m_ColorMode: 0, m_DefaultColor: { r: 0.5, g: 0.5, b: 0.5, a: 1 } };
      case 'Specular': return { ...base, m_Type: 'UnityEditor.ShaderGraph.ColorRGBMaterialSlot', m_DisplayName: 'Specular Color', m_SlotType: 0, m_ShaderOutputName: 'Specular',
        m_StageCapability: 2, m_Value: { x: 0.5, y: 0.5, z: 0.5 }, m_DefaultValue: vec(3), m_ColorMode: 0, m_DefaultColor: { r: 0.5, g: 0.5, b: 0.5, a: 1 } };
      case 'Emission': return { ...base, m_Type: 'UnityEditor.ShaderGraph.ColorRGBMaterialSlot', m_DisplayName: 'Emission', m_SlotType: 0, m_ShaderOutputName: 'Emission',
        m_StageCapability: 2, m_Value: vec(3), m_DefaultValue: vec(3), m_ColorMode: 1, m_DefaultColor: { r: 0, g: 0, b: 0, a: 1 } };
      case 'NormalTS': return { ...base, m_Type: 'UnityEditor.ShaderGraph.NormalMaterialSlot', m_DisplayName: 'Normal (Tangent Space)', m_SlotType: 0,
        m_ShaderOutputName: 'NormalTS', m_StageCapability: 2, m_Value: vec(3), m_DefaultValue: vec(3), m_Space: 3 };
      default: {
        const display = { Occlusion: 'Ambient Occlusion', AlphaClipThreshold: 'Alpha Clip Threshold' }[desc] ?? desc;
        const value = { Smoothness: 0.5, Occlusion: 1, Alpha: 1, AlphaClipThreshold: 0.5 }[desc] ?? 0;
        return { ...base, m_Type: 'UnityEditor.ShaderGraph.Vector1MaterialSlot', m_DisplayName: display, m_SlotType: 0, m_ShaderOutputName: desc,
          m_StageCapability: 2, m_Value: value, m_DefaultValue: value };
      }
    }
  };
  const block = (stage, desc, i) => {
    const key = `${stage}.${desc}`;
    const s = blockSlot(key, desc);
    docs.push(s);
    const node = nodeBase('BlockNode', `block.${key}`, `${stage === 'v' ? 'VertexDescription' : 'SurfaceDescription'}.${desc}`, 0, i * 60, 0,
      { m_SerializedDescriptor: `${stage === 'v' ? 'VertexDescription' : 'SurfaceDescription'}.${desc}` });
    node.m_DrawState = rect(0, 0, 0, 0);
    node.m_PreviewExpanded = true;
    node.m_Slots.push({ m_Id: s.m_ObjectId });
    docs.push(node);
    nodes.push(node.m_ObjectId);
    return node.m_ObjectId;
  };
  const vertexBlocks = ['Position', 'Normal', 'Tangent'].map((d, i) => block('v', d, i));
  if (vfn) edge(vfn.m_ObjectId, spec.vertex.inputs.length, vertexBlocks[0], 0);
  const fragmentDescs = spec.blocks;
  const fragmentBlocks = fragmentDescs.map((d, i) => block('f', d, i));
  spec.outputs.forEach(([param, , blockName], i) => {
    const target = fragmentBlocks[fragmentDescs.indexOf(blockName ?? param)];
    if (!target) throw new Error(`${name}: no block for ${param}`);
    edge(fn.m_ObjectId, outBase + i, target, 0);
  });

  // Target.
  const targetId = id('target'), subId = id('subtarget');
  const transparent = spec.surface === 'transparent';
  const target = { m_SGVersion: 1, m_Type: 'UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget', m_ObjectId: targetId, m_Datas: [],
    m_ActiveSubTarget: { m_Id: subId }, m_AllowMaterialOverride: false, m_SurfaceType: transparent ? 1 : 0, m_ZTestMode: 4, m_ZWriteControl: 0,
    m_AlphaMode: spec.blend === 'additive' ? 2 : 0, m_RenderFace: spec.faces === 'both' ? 0 : 2, m_AlphaClip: Boolean(spec.clip), m_CastShadows: !transparent, m_ReceiveShadows: true, m_DisableTint: false,
    m_AdditionalMotionVectorMode: 0, m_AlembicMotionVectors: false, m_SupportsLODCrossFade: false, m_CustomEditorGUI: '', m_SupportVFX: false };
  const sub = spec.decal
    ? { m_SGVersion: 0, m_Type: 'UnityEditor.Rendering.Universal.ShaderGraph.UniversalDecalSubTarget', m_ObjectId: subId,
      m_DecalData: { affectsAlbedo: true, affectsNormalBlend: false, affectsNormal: false, affectsMAOS: false, affectsEmission: false, drawOrder: 0,
        supportLodCrossFade: false, angleFade: false } }
    : { m_SGVersion: 2, m_Type: 'UnityEditor.Rendering.Universal.ShaderGraph.UniversalLitSubTarget', m_ObjectId: subId,
      m_WorkflowMode: spec.specular ? 0 : 1, m_NormalDropOffSpace: 0, m_ClearCoat: false, m_BlendModePreserveSpecular: spec.preserveSpecular !== false };
  docs.push(target, sub);

  const category = { m_SGVersion: 0, m_Type: 'UnityEditor.ShaderGraph.CategoryData', m_ObjectId: id('category'), m_Name: '',
    m_ChildObjectList: properties.map(p => ({ m_Id: p.m_ObjectId })) };
  docs.push(category, ...properties);
  const graph = { m_SGVersion: 3, m_Type: 'UnityEditor.ShaderGraph.GraphData', m_ObjectId: id('graph'),
    m_Properties: properties.map(p => ({ m_Id: p.m_ObjectId })), m_Keywords: [], m_Dropdowns: [], m_CategoryData: [{ m_Id: category.m_ObjectId }],
    m_Nodes: nodes.map(n => ({ m_Id: n })), m_GroupDatas: [], m_StickyNoteDatas: [], m_Edges: edges,
    m_VertexContext: { m_Position: { x: 0, y: 0 }, m_Blocks: vertexBlocks.map(b => ({ m_Id: b })) },
    m_FragmentContext: { m_Position: { x: 0, y: 200 }, m_Blocks: fragmentBlocks.map(b => ({ m_Id: b })) },
    m_PreviewData: { serializedMesh: { m_SerializedMesh: '{"mesh":{"instanceID":0}}', m_Guid: '' }, preventRotation: false },
    m_Path: 'OpenCity', m_GraphPrecision: 1, m_PreviewMode: 2, m_OutputNode: { m_Id: '' }, m_SubDatas: [], m_ActiveTargets: [{ m_Id: targetId }] };
  return [graph, ...docs].map(d => JSON.stringify(d, null, 4)).join('\n\n') + '\n';
}

const WORLD = [['PosWS', 'pos'], ['NormalWS', 'normal'], ['TangentWS', 'tangent']];
export const GRAPHS = {
  SG_FacadeWall: { fn: 'OCWall', inputs: [['Face', 'uv0'], ['Mat', 'uv1'], ['Info', 'uv2'], ['Tint', 'color'], ...WORLD],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Metallic', 1], ['Smoothness', 1], ['Occlusion', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_FacadeGlass: { fn: 'OCGlass', specular: true, inputs: [['Face', 'uv0'], ['Room', 'uv2'], ['Pane', 'uv1'], ['Tint', 'color'], ...WORLD, ['ViewWS', 'view']],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Specular', 3], ['Smoothness', 1], ['Occlusion', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Specular', 'Smoothness', 'Emission', 'Occlusion'] },
  // Not preserve-specular: like three.js's normal blending, the reflection and the glow are scaled by the opacity too, so
  // the glass is no grey veil of sky by day.
  // Occlusion: a site pane's sky reflection by day (the inside of a building is not the open sky the probe holds).
  SG_ClearGlass: { fn: 'OCClearGlass', surface: 'transparent', preserveSpecular: false, inputs: [['Face', 'uv0'], ['Light', 'uv2'], ['Tint', 'color']],
    outputs: [['BaseColor', 3], ['Metallic', 1], ['Smoothness', 1], ['Alpha', 1], ['Emission', 3], ['Occlusion', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion', 'Alpha'] },
  // Light pools (the browser's additive floor decals): unlit, so the specular workflow with no specular and a black base.
  SG_Pool: { fn: 'OCPool', surface: 'transparent', blend: 'additive', specular: true, inputs: [['Face', 'uv0'], ['Light', 'uv2'], ['Tint', 'color'], ['PosWS', 'pos']],
    outputs: [['BaseColor', 3], ['Smoothness', 1], ['Specular', 3], ['Alpha', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Specular', 'Smoothness', 'Emission', 'Occlusion', 'Alpha'] },
  SG_Ground: { fn: 'OCGround', inputs: [['Mat', 'uv1'], ['Tint', 'color'], ...WORLD],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Smoothness', 1], ['Occlusion', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_Painted: { fn: 'OCPainted', inputs: [['Mat', 'uv1'], ['Light', 'uv2'], ['Tint', 'color'], ['PosWS', 'pos'], ['NormalWS', 'normal']],
    outputs: [['BaseColor', 3], ['Metallic', 1], ['Smoothness', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  // Street trees (tools/look/build_trees.py): bark opaque; leaves alpha-clipped cards drawn from both sides.
  // Car body paint (lane U5 polish 2): URP Lit's paint plus the browser's crash marks from the dent binding's mark stream (uv3).
  // The GLB importer gives every wear material of a car this graph (OpenCity.EditorTools.Vehicles.GlbImporter).
  SG_CarPaint: { fn: 'OCCarPaint', source: 'OpenCityCarPaint.hlsl',
    inputs: [['Marks', 'uv3'], ['PosOS', 'posOS'], ['PosWS', 'pos'], ['Uv', 'uv0'], ['Tint', 'prop:_BaseColor'], ['Finish', 'vec:_Finish'], ['Bump', 'tex:_BumpMap']],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Metallic', 1], ['Smoothness', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_TreeBark: { fn: 'OCTreeBark', inputs: [['Face', 'uv0']],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Smoothness', 1], ['Occlusion', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_TreeLeaves: { fn: 'OCTreeLeaves', clip: true, faces: 'both', inputs: [['Face', 'uv0'], ['Shade', 'color'], ['Tint', 'prop:_Tint']],
    outputs: [['BaseColor', 3], ['NormalTS', 3], ['Smoothness', 1], ['Occlusion', 1], ['Emission', 3], ['Alpha', 1], ['AlphaClipThreshold', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion', 'Alpha', 'AlphaClipThreshold'] },
  // Sign faces: the sign atlas (a global texture) through each face's atlas rectangle.
  SG_Sign: { fn: 'OCSign', inputs: [['Face', 'uv0'], ['Rect', 'uv1'], ['Glow', 'uv2'], ['PosWS', 'pos'], ['NormalWS', 'normal']],
    outputs: [['BaseColor', 3], ['Metallic', 1], ['Smoothness', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  // Traffic cars and signal faces (lane U6): the part id in the vertex colour, the paint and the lit lamps in the Renderer Shader User
  // Value, in its own include (OpenCityCar.hlsl), so a car change recompiles no look shader.
  SG_Car: { fn: 'OCCar', source: 'OpenCityCar.hlsl', inputs: [['Part', 'color']], outputs: [['BaseColor', 3], ['Metallic', 1], ['Smoothness', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  // Mid and far crowd figures (lane U7b, OpenCity.Crowd.CrowdFar): flat part colours per instance and part from the
  // _OC_CrowdTints buffer (every figure's tints, written once a frame; the draw's first figure in _OC_CrowdBase), in its own
  // include (OpenCityCrowd.hlsl), so a change to it recompiles no look shader.
  SG_CrowdFigure: { fn: 'OCCrowdFigure', source: 'OpenCityCrowd.hlsl', inputs: [['Face', 'uv0']], outputs: [['BaseColor', 3], ['Smoothness', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_RoadMarking: { fn: 'OCMarking', decal: true, inputs: [['PosWS', 'pos'], ['Tint', 'prop:_Tint']],
    outputs: [['BaseColor', 3], ['Alpha', 1]], blocks: ['BaseColor', 'Alpha'] },
  // The cloud layer (a dome round the camera): emission only, plain alpha blending (no preserved specular, which would add
  // the emission and the fog at full strength where the sky is clear).
  SG_Clouds: { fn: 'OCClouds', surface: 'transparent', specular: true, preserveSpecular: false, inputs: [['PosWS', 'pos']],
    outputs: [['BaseColor', 3], ['Smoothness', 1], ['Specular', 3], ['Alpha', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Specular', 'Smoothness', 'Emission', 'Occlusion', 'Alpha'] },
  // The far field (OpenCity.Look.FarField, the browser's horizon): masses, the land ring, the sea and bay, the night lights.
  SG_FarMass: { fn: 'OCFarMass', inputs: [['Face', 'uv0'], ['Grid', 'uv1'], ['Win', 'uv2'], ['Info', 'uv3'], ['Tint', 'color']],
    outputs: [['BaseColor', 3], ['Smoothness', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_FarLand: { fn: 'OCFarLand', inputs: [['Info', 'uv0'], ['Tint', 'color'], ['PosWS', 'pos']],
    outputs: [['BaseColor', 3], ['Smoothness', 1]],
    blocks: ['BaseColor', 'NormalTS', 'Metallic', 'Smoothness', 'Emission', 'Occlusion'] },
  // Water: emission only (the specular workflow, black base, no specular) except MINIMAL's flat shaded plane.
  SG_Water: { fn: 'OCWater', specular: true, inputs: [['Info', 'uv0'], ['PosWS', 'pos']],
    outputs: [['BaseColor', 3], ['Smoothness', 1], ['Specular', 3], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Specular', 'Smoothness', 'Emission', 'Occlusion'] },
  SG_FarLights: { fn: 'OCFarLight', surface: 'transparent', blend: 'additive', specular: true, faces: 'both', inputs: [['Corner', 'uv0'], ['Centre', 'uv1']],
    vertex: { fn: 'OCFarLightVertex', inputs: [['PosWS', 'pos'], ['Corner', 'uv0']] },
    outputs: [['BaseColor', 3], ['Smoothness', 1], ['Specular', 3], ['Alpha', 1], ['Emission', 3]],
    blocks: ['BaseColor', 'NormalTS', 'Specular', 'Smoothness', 'Emission', 'Occlusion', 'Alpha'] },
};

// ---- materials ----------------------------------------------------------------------------------------------------
// A Shader Graph material, or with `shader` another shader reference (the sky: URP 17 has no Shader Graph skybox target, so
// the sky uses the built-in Skybox/Procedural; tools/check-materials.mjs lists it as the one exception).
function material(name, graph, { colors = {}, floats = {}, shader = null, queue = -1 } = {}) {
  const colorLines = Object.entries(colors).map(([k, [r, g, b, a]]) => `    - ${k}: {r: ${r}, g: ${g}, b: ${b}, a: ${a}}`).join('\n');
  const floatLines = Object.entries(floats).map(([k, v]) => `    - ${k}: ${v}`).join('\n');
  return `%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {fileID: 0}
  m_PrefabInstance: {fileID: 0}
  m_PrefabAsset: {fileID: 0}
  m_Name: ${name}
  m_Shader: ${shader ?? `{fileID: -6465566751694194690, guid: ${guidOf(`${LOOK}/Shaders/${graph}.shadergraph`)}, type: 3}`}
  m_Parent: {fileID: 0}
  m_ModifiedSerializedProperties: 0
  m_ValidKeywords: []
  m_InvalidKeywords: []
  m_LightmapFlags: 4
  m_EnableInstancingVariants: 1
  m_DoubleSidedGI: 0
  m_CustomRenderQueue: ${queue}
  stringTagMap: {}
  disabledShaderPasses: []
  m_LockedProperties:
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs: []
    m_Ints: []
    m_Floats:${floatLines ? `\n${floatLines}` : ' []'}
    m_Colors:${colorLines ? `\n${colorLines}` : ' []'}
  m_BuildTextureStacks: []
  m_AllowLocking: 1
`;
}

// Linear paint colours (the browser's road paint: #e4dfcb white, #deba64 yellow).
const lin = c => { const v = c / 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
const hexLinear = (hex, a = 1) => [...[0, 2, 4].map(i => +lin(parseInt(hex.slice(i, i + 2), 16)).toFixed(4)), a];
export const MATERIALS = {
  Wall: ['SG_FacadeWall'], Glass: ['SG_FacadeGlass'], ClearGlass: ['SG_ClearGlass'], Ground: ['SG_Ground'], Painted: ['SG_Painted'],
  Sign: ['SG_Sign'], Car: ['SG_Car'], Pool: ['SG_Pool'], TreeBark: ['SG_TreeBark'], TreeLeaves: ['SG_TreeLeaves', { colors: { _Tint: [1, 1, 1, 1] } }],
  CrowdFigure: ['SG_CrowdFigure'],
  MarkingWhite: ['SG_RoadMarking', { colors: { _Tint: hexLinear('e4dfcb', 0.92) } }],
  MarkingYellow: ['SG_RoadMarking', { colors: { _Tint: hexLinear('deba64', 0.92) } }],
  // First of the transparent queue: after the opaque city and the skybox, before any glass or pool (the dome sits on the
  // camera, so sorting by distance would draw it last, over the glass).
  Clouds: ['SG_Clouds', { queue: 2501 }],
  FarMass: ['SG_FarMass'], FarLand: ['SG_FarLand'], Water: ['SG_Water'],
  // After the clouds: a far light low over the horizon shows through the dome's haze, as the browser draws it last.
  FarLights: ['SG_FarLights', { queue: 2502 }],
  // Last: the browser draws its rain after the scene (renderOrder 8), over the glass. The streaks are the GameSystems weather
  // kit's (com.gamesystems.weather Runtime/Unity: SG_Precipitation, pinned by kits.lock.json; tools/check-materials.mjs KIT_GRAPHS).
  Rain: [null, { queue: 3050, shader: `{fileID: -6465566751694194690, guid: ${KIT_GRAPHS_BY_NAME.SG_Precipitation}, type: 3}` }],
};

// The sky (Skybox/Procedural, a built-in shader: fileID 106 in the built-in extra resources), tuned towards the browser's
// noon dome; the look scene's sky reflection probe takes its colour from it.
export const SKY = { path: `${LOOK}/Settings/Sky.mat`, shader: '{fileID: 106, guid: 0000000000000000f000000000000000, type: 0}',
  floats: { _SunDisk: 2, _SunSize: 0.035, _SunSizeConvergence: 6, _AtmosphereThickness: 0.82, _Exposure: 1.45 },
  colors: { _SkyTint: [0.52, 0.55, 0.6, 1], _GroundColor: [0.33, 0.31, 0.29, 1] } };

// ---- run --------------------------------------------------------------------------------------------------------------
for (const [name, spec] of Object.entries(GRAPHS)) {
  emit(`${LOOK}/Shaders/${name}.shadergraph`, shaderGraph(name, spec));
  emit(`${LOOK}/Shaders/${name}.shadergraph.meta`, shaderGraphMeta(`${LOOK}/Shaders/${name}.shadergraph`));
}
for (const include of ['OpenCityLook.hlsl', 'OpenCityCrowd.hlsl', 'OpenCityCarPaint.hlsl']) emit(`${LOOK}/Shaders/${include}.meta`, simpleMeta(`${LOOK}/Shaders/${include}`, 'ShaderIncludeImporter'));
for (const [name, [graph, options]] of Object.entries(MATERIALS)) {
  emit(`${RES}/Materials/${name}.mat`, material(name, graph, options));
  emit(`${RES}/Materials/${name}.mat.meta`, `fileFormatVersion: 2
guid: ${guidOf(`${RES}/Materials/${name}.mat`)}
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 2100000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
`);
}
emit(SKY.path, material('Sky', null, SKY));
emit(`${SKY.path}.meta`, `fileFormatVersion: 2
guid: ${guidOf(SKY.path)}
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 2100000
  userData:
  assetBundleName:
  assetBundleVariant:
`);
const textures = JSON.parse(readFileSync(join(ROOT, RES, 'Textures', 'textures.json'), 'utf8'));
for (const [file, rows, srgb, wrap] of [['facade_albedo.jpg', textures.facade.length, true, 0], ['facade_nrm.jpg', textures.facade.length, false, 0],
  ['ground_albedo.jpg', textures.ground.length, true, 0], ['ground_nrm.jpg', textures.ground.length, false, 0], ['rooms.jpg', textures.roomCount, true, 1]]) {
  emit(`${RES}/Textures/${file}.meta`, arrayTextureMeta(`${RES}/Textures/${file}`, { rows, srgb, wrap }));
}
emit(`${RES}/Textures/textures.json.meta`, simpleMeta(`${RES}/Textures/textures.json`, 'TextScriptImporter'));
// The street trees (tools/look/build_trees.py): bark, oak leaves, conifer leaves; the leaves keep their alpha-test coverage in the mips.
emit(`${RES}/Trees/trees_albedo.png.meta`, arrayTextureMeta(`${RES}/Trees/trees_albedo.png`, { rows: 3, srgb: true, coverage: true }));
emit(`${RES}/Trees/trees_nrm.png.meta`, arrayTextureMeta(`${RES}/Trees/trees_nrm.png`, { rows: 3, srgb: false }));
// The sign atlas (tools/look/build_signs.py): one 2D sRGB texture, clamped, sharp at grazing angles.
emit(`${RES}/Signs/signs.png.meta`, arrayTextureMeta(`${RES}/Signs/signs.png`, { rows: 1, srgb: true, wrap: 1, shape: 1, aniso: 8 }));
// The bus stop pane atlas (tools/look/build_signs.py, transit/shelter-view.js's drawings): the same 2D sRGB import.
emit(`${RES}/Signs/panes.png.meta`, arrayTextureMeta(`${RES}/Signs/panes.png`, { rows: 1, srgb: true, wrap: 1, shape: 1, aniso: 8 }));

// Every other file and folder of the look (and the few files the lane adds elsewhere) gets a stable meta.
// (The look scene, Assets/OpenCity/Scenes/LookStub.unity, is written by Unity, which keeps its own meta.)
const EXTRA = ['Assets/OpenCity/Editor/Ci/CiLook.cs', 'Assets/OpenCity/Runtime/Smoke/SmokeRoutes.cs', 'Assets/OpenCity/Tests/EditMode/LookKitTests.cs'];
function walk(dir) {
  const abs = join(ROOT, dir);
  if (!existsSync(abs)) return;
  emit(`${dir}.meta`, folderMeta(dir));
  for (const entry of readdirSync(abs).sort()) {
    if (entry.endsWith('.meta')) continue;
    const p = `${dir}/${entry}`;
    if (statSync(join(ROOT, p)).isDirectory()) { walk(p); continue; }
    if (existsSync(join(ROOT, `${p}.meta`)) && !check) continue;
    metaFor(p);
  }
}
function metaFor(p) {
  if (p.endsWith('.cs')) emit(`${p}.meta`, scriptMeta(p));
  else if (p.endsWith('.asmdef')) emit(`${p}.meta`, simpleMeta(p, 'AssemblyDefinitionImporter'));
  else if (p.endsWith('.bytes') || p.endsWith('.json') || p.endsWith('.txt') || p.endsWith('.md')) emit(`${p}.meta`, simpleMeta(p, 'TextScriptImporter'));
  else if (p.endsWith('.shader')) emit(`${p}.meta`, simpleMeta(p, 'ShaderImporter')); // the running clock's sky, written by hand
  else if (p.endsWith('.unity')) emit(`${p}.meta`, simpleMeta(p, 'DefaultImporter'));
  else if (p.endsWith('.hlsl') || p.endsWith('.shadergraph') || p.endsWith('.mat') || p.endsWith('.jpg') || p.endsWith('.png')) { /* written above */ }
  else problems.push(`${p}: no meta rule`);
}
walk(LOOK);
for (const p of EXTRA) if (existsSync(join(ROOT, p))) metaFor(p);

if (problems.length) { console.error(`make-assets: ${problems.length} problem(s)\n  ${problems.join('\n  ')}`); process.exit(1); }
console.log(check ? 'make-assets: up to date' : `make-assets: ${written.length} file(s) written${written.length ? `\n  ${written.join('\n  ')}` : ''}`);

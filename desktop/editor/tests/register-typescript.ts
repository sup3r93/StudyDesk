import { registerHooks } from 'node:module';

/** Resolve only local editor TypeScript modules for Node's built-in test runner; production Vite resolution is unchanged. */
registerHooks({
  resolve(specifier, context, nextResolve) {
    try {
      return nextResolve(specifier, context);
    } catch (error) {
      if (
        specifier.startsWith('.') &&
        !/\.[a-z]+$/i.test(specifier) &&
        context.parentURL?.includes('/desktop/editor/') &&
        (error as NodeJS.ErrnoException).code === 'ERR_MODULE_NOT_FOUND'
      )
        return nextResolve(specifier + '.ts', context);
      throw error;
    }
  },
});
